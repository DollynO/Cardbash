import unittest

from analysis_report import score, summary
from trials import SCENES, key, plan


class BudgetTests(unittest.TestCase):
    def setUp(self):
        self.plans = [plan(scene,'Fireball',3,42,leg,'balanced') for scene in SCENES for leg in 'AB']
        self.rows = []
        for s in self.plans:
            ids = list(range(len(s['actors'])))
            players = [dict(id=i,x=a['x'],y=a['y'],hp=100) for i,a in enumerate(s['actors'])]
            run = dict(spec=s, ids=ids, overflow=False, build='test', inputs=[[] for i in ids],
                       elapsed=s['ticks'], hits=[],
                       samples=[dict(tick=t,players=players) for t in range(0,s['ticks'],6)])
            self.rows.append(summary(run,s))
        self.run_data = run

    def test_bounds(self):
        self.assertEqual(score(self.rows,self.plans)['score'],0)
        for points,expected in [(990,'pass'),(1010,'pass'),(1000,'pass'),(989.999,'fail'),(1010.001,'fail')]:
            for row in self.rows:
                row['damage'] = points*6*row['seconds']/1000
            result = score(self.rows,self.plans)
            self.assertAlmostEqual(result['score'],points)
            self.assertEqual(result['budget'],expected)
            self.assertEqual(result['evidence'],'inconclusive')

    def test_population(self):
        self.assertRaises(ValueError,score,self.rows[:-1],self.plans)
        self.assertRaises(ValueError,score,self.rows[:-1],self.plans[:-1])
        self.assertRaises(ValueError,score,self.rows[:-2],self.plans[:-2])
        self.assertRaises(ValueError,score,self.rows[:-1]+self.rows[:1],self.plans)
        for field,value in [('build','different'),('cohort','human'),('damage',-1),('utility',float('nan'))]:
            self.assertRaises(ValueError,score,[dict(self.rows[0],**{field:value})]+self.rows[1:],self.plans)
        self.rows[0]['unpriced'] = True
        self.assertEqual(score(self.rows,self.plans)['budget'],'incomplete')

    def test_uneven(self):
        for row in self.rows[:2]:
            row['damage'] = row['seconds']*6
        for row,s in zip(self.rows[:2],self.plans[:2]):
            extra = dict(s,seed=12)
            self.plans.append(extra)
            self.rows.append(dict(row,trial=key(extra),seed=12))
        self.assertEqual(score(self.rows,self.plans)['score'],250)

    def test_coverage(self):
        run = self.run_data
        spec = run['spec']
        self.assertEqual(len(run['ids']),6)
        self.assertRaises(ValueError,summary,dict(run,overflow=True),spec)
        self.assertRaises(ValueError,summary,dict(run,ids=run['ids'][:-1]),spec)
        self.assertRaises(ValueError,summary,dict(run,elapsed=0),spec)

    def test_loss_and_support_are_counted_once(self):
        run = self.run_data
        spec = run['spec']
        actor = spec['actor']
        target = 0
        guid = spec['actors'][actor]['guid']
        hit = dict(tick=6, actor=actor, target=target, guid=guid, item=None, raw=3, loss=.1, lethal=False)
        run['hits'] = [dict(hit,tick=t) for t in range(250)]
        run['hits'].append(dict(hit,tick=252,guid=None))
        run['effects'] = [dict(kind='cast',actor=actor,guid=guid,tick=1),
                          dict(kind='heal',target=actor,raw=100,useful=10),
                          dict(kind='guard',actor=actor,target=actor-1,amount=10),
                          dict(kind='absorbed',actor=actor,target=actor-1,amount=7)]
        row = summary(run,spec)
        self.assertAlmostEqual(row['damage'],25)
        self.assertEqual(row['hits'],250)
        self.assertAlmostEqual(row['unattributed'],.1)
        self.assertEqual(row['received_healing'],10)
        self.assertEqual(row['absorbed'],7)
        self.assertTrue(row['unpriced'])

    def test_replay_tolerance(self):
        from trials import compare
        def trace(x):
            return dict(build='same',ids=[1],elapsed=6,hits=[],
                        samples=[dict(tick=0,players=[dict(id=1,x=x,y=0,hp=100,stacks=0)])])
        compare(trace(0),trace(5))
        with self.assertRaisesRegex(ValueError, 'tick 0 p1.x'):
            compare(trace(0),trace(6))

    def test_corrupt_record(self):
        import json
        import tempfile
        from pathlib import Path
        from analysis_report import report
        with tempfile.TemporaryDirectory() as tmp:
            out = Path(tmp)
            spec = self.plans[0]
            (out/'manifest.json').write_text(json.dumps(dict(schema=1,cohort='bot',plans=[spec])))
            trial = out/key(spec)
            trial.mkdir()
            (trial/'result.json').write_text('{}')
            (trial/'complete.json').write_text('{"sha256":"changed"}')
            self.assertRaisesRegex(ValueError,'corrupt trial',report,out)

    def test_seed_pair_bootstrap(self):
        for row,s in list(zip(self.rows,self.plans)):
            row['damage'] = row['seconds']*6
            other = dict(s,seed=8)
            self.rows.append(dict(row,trial=key(other),seed=8))
            self.plans.append(other)
        result = score(self.rows,self.plans)
        self.assertEqual(result['bootstrap95'],[1000,1000])
        self.assertEqual(result['evidence'],'inconclusive')

    def test_invalid_loadout_and_seed(self):
        from trials import validate
        s = self.plans[0]
        self.assertRaises(ValueError,validate,dict(s,tier=4))
        self.assertRaises(ValueError,validate,dict(s,actors=s['actors'][:-1]))
        self.assertRaises(ValueError,validate,dict(s,seed=-1))
