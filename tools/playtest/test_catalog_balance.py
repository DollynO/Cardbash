import csv
import json
from pathlib import Path
import tempfile
import unittest

from catalog_balance import (CARDS, ITEMS, CATALOG, SCENES, context, evaluate, measure,
                             schedule, write_report)
from trials import family, validate


class CatalogTests(unittest.TestCase):
    def test_entire_roster(self):
        names = [*CARDS, *ITEMS]
        self.assertEqual(len(set(names)), len(CATALOG['abilities']) + len(CATALOG['items']))
        jobs, comparisons = schedule(names, 'auto', 42, 1, 3)
        self.assertEqual(set(names), set(comparisons))
        for experiment in jobs.values():
            validate(experiment['spec'])
        for name, pairs in comparisons.items():
            self.assertEqual({leg for scene,_,leg,_,_ in pairs if scene=='duel'}, {'A','B'})
            for _,_,_,base,test in pairs:
                self.assertNotEqual(base, test)
                a, b = jobs[base], jobs[test]
                self.assertEqual(a['spec']['seed'], b['spec']['seed'])
                index = b['spec']['actor']
                if name in ITEMS:
                    self.assertEqual(a['spec'], b['spec'])
                    self.assertEqual(a['build']['items']+[ITEMS[name]], b['build']['items'])
                else:
                    self.assertEqual(CARDS[name], b['spec']['actors'][index]['guid'])
                    self.assertEqual(a['spec']['actors'][index]['guid'], b['build']['companion'])
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp)
            self.assertEqual(write_report(out, comparisons, {}, dict(settings=dict(tier=3,pairs=1,seed=42))),0)
            with (out/'cards.csv').open() as f:
                self.assertEqual({r['card'] for r in csv.DictReader(f)},set(names))
            self.assertEqual(len(json.loads((out/'report.json').read_text())['cards']),len(names))

    def test_contexts(self):
        for name,tag in [('Deflection','Strike'), ('Power Attack','Strike'), ('Railgun','DamagingProjectile')]:
            skill = context(name)[0][0]
            self.assertIn(tag, CATALOG['abilities'][CARDS[skill]]['tags'])
        for item in ITEMS:
            tags = CATALOG['items'][ITEMS[item]]['tags']
            if 'Conversion' in tags:
                skill = context(item)[0][0]
                self.assertIn(next(t[5:] for t in tags if t.startswith('From:')),
                              CATALOG['abilities'][CARDS[skill]]['tags'])
        self.assertEqual(family('Orbiting Ice Shard',1),'support')
        self.assertEqual(family('Orbiting Ice Shard',3),'orbit')
        self.assertEqual(family('Aegis'),'support')
        self.assertEqual(family('Charging Beam'),'channel')

    def test_weighted_margin_and_missing_leg(self):
        name = 'Life Armour'
        _, matches = schedule([name],'all',42,2,3)
        comparisons = matches[name]
        results = {}
        for scene,seed,leg,base,test in comparisons:
            metrics = dict(build='test',hp_margin=0,casts=2,primary_casts=2,win=0,death=0,
                           damage=10,primary_damage=10,taken=3,healing=0,absorbed=0,early=False)
            results[base] = metrics
            results[test] = dict(metrics,hp_margin=SCENES[scene][1]*(8 if scene=='duel' else 0))
        row = evaluate(name,comparisons,results)
        self.assertEqual((row['delta_hp_s'],row['ci_low'],row['ci_high']),(2,2,2))
        self.assertEqual(row['pairs'],2)
        with self.assertRaises(ValueError):
            evaluate(name,comparisons[:-1],results)
        results[test] = None
        row = evaluate(name,comparisons,results)
        self.assertEqual(row['status'],'failed')
        self.assertNotIn('delta_hp_s',row)

    def test_final_interval(self):
        run = dict(spec=dict(actor=0,actors=[dict(guid='spell'),{}],ticks=6),
                   initial=[dict(id=1,team=0),dict(id=2,team=1)],ids=[1,2],build='test',
                   peak_kib=1,elapsed=6,overflow=False,
                   samples=[dict(tick=0,players=[dict(id=1,hp=95),dict(id=2,hp=10)])],
                   hits=[dict(tick=6,actor=1,target=2,loss=10,lethal=True,guid='spell',item=None)],
                   effects=[dict(tick=3,kind='heal',target=1,useful=5)])
        self.assertEqual(measure(run)['hp_margin'],100)
        self.assertRaises(ValueError,measure,dict(run,overflow=True))
        self.assertRaises(ValueError,measure,dict(run,hits=[],elapsed=4))

    def test_completed_roster_and_corruption(self):
        from catalog_balance import digest, load_results
        jobs, comparisons = schedule([*CARDS, *ITEMS], 'auto', 42, 1, 3)
        metrics = dict(build='synthetic',hp_margin=0,casts=0,primary_casts=0,win=0,death=0,
                       damage=0,primary_damage=0,taken=0,healing=0,absorbed=0,early=False)
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp)
            for code,experiment in jobs.items():
                folder = out/'trials'/code
                folder.mkdir(parents=True)
                record = folder/'result.json'
                record.write_text(json.dumps(dict(code=code,metrics=metrics,checksum=digest([experiment,metrics]))))
            results = load_results(out,jobs)
            settings = dict(tier=3,pairs=1,seed=42)
            self.assertEqual(write_report(out,comparisons,results,dict(settings=settings)),len(comparisons))
            rows = json.loads((out/'report.json').read_text())['cards']
            self.assertTrue(all(row['delta_hp_s']==0 for row in rows))
            record.write_text(record.read_text().replace('"hp_margin": 0','"hp_margin": 10'))
            with self.assertRaisesRegex(ValueError,'Corrupt sample'):
                load_results(out,jobs)
