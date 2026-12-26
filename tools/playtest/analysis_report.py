"""Balance7 v1. Score only observed HP, preserving paired sampling units."""
from collections import defaultdict
from fractions import Fraction
import hashlib
import csv
import json
import math
import random
from statistics import mean

from trials import SCENES, key, validate, save


def require(condition, reason):
    if not condition:
        raise ValueError(reason)


def summary(run, spec):
    require(run['spec']==spec and not run['overflow'], 'incompatible or truncated trial')
    ids = run['ids']
    require(len(set(ids))==len(ids)==len(spec['actors']), 'actor count')
    require(len(run['inputs'])==len(ids), 'missing actor inputs')
    actor = ids[spec['actor']]
    guid = spec['actors'][spec['actor']]['guid']
    ticks = run['elapsed']
    require(0<ticks<=spec['ticks'], 'elapsed ticks')
    require([s['tick'] for s in run['samples']]==list(range(0,ticks,6)), 'missing sample')
    distances = []
    enemies = {pid for pid,a in zip(ids,spec['actors']) if a['team']!=spec['actors'][spec['actor']]['team']}
    for sample in run['samples']:
        players = {p['id']:p for p in sample['players']}
        require(set(players)==set(ids),'missing player')
        p = players[actor]
        if p['hp']>0:
            live = [players[i] for i in enemies if players[i]['hp']>0]
            if live:
                distances.append(min(math.hypot(p['x']-q['x'], p['y']-q['y']) for q in live))
    require(distances and min(distances)<900, 'no combat exposure')
    hits = run['hits']
    require(ticks==spec['ticks'] or any(h['lethal'] for h in hits), 'unexplained early end')
    for h in hits:
        require(0<=h['tick']<=ticks and h['target'] in ids and 0<=h['loss']<=h['raw']+.001,'invalid hit')
    own = [h for h in hits if h['actor']==actor and h['target'] in enemies]
    priced = [h for h in own if h['guid']==guid and not h['item']]
    damage = sum(h['loss'] for h in priced)
    other = sum(h['loss'] for h in own)-damage
    effects = run.get('effects',[])
    casts = [e for e in effects if e['kind']=='cast' and e['actor']==actor and e['guid']==guid]
    def guard(kind):
        return sum(e['amount'] for e in effects if e['kind']==kind and e['actor']==actor)
    if spec['scenario']=='burst' and spec['ability']=='Fireball' and effects:
        require(all(e['tick']>=360 for e in casts), 'premature burst')
        require(any(360<=e['tick']<435 for e in casts) and any(e['tick']>=540 for e in casts),
                'missing burst engagement')
    return dict(schema=1, trial=key(spec), scenario=spec['scenario'], seed=spec['seed'], leg=spec['leg'],
                cohort='bot', build=run['build'], config=spec['config'], ability=spec['ability'], guid=guid,
                tier=spec['tier'], planned_ticks=spec['ticks'], elapsed_ticks=ticks, seconds=spec['ticks']/60,
                complete=True, early=ticks<spec['ticks'], damage=damage,
                healing=sum(e['useful'] for e in effects if e['kind']=='mend' and e['actor']==actor and e['guid']==guid),
                absorbed=guard('absorbed'), utility=0, cost=0,
                casts=len(casts), generated=guard('guard'), expired=guard('expired')+guard('replaced'),
                received_healing=sum(e['useful'] for e in effects if e['kind']=='heal' and e['target']==actor),
                unowned_loss=sum(h['loss'] for h in hits if h['actor'] not in ids),
                charge_cap_samples=sum(next(p for p in s['players'] if p['id']==actor).get('stacks')==
                    next(p for p in run['initial'] if p['id']==actor)['abilities'][0]['max_stacks']
                    for s in run['samples']) if 'initial' in run else None,
                unpriced=spec['ability']!='Fireball' or other>.001, unattributed=other,
                hits=len(priced), targets=len({h['target'] for h in priced}),
                overkill=sum(h['raw']-h['loss'] for h in priced),
                survival_ticks=next((h['tick'] for h in hits if h['target']==actor and h['lethal']),ticks),
                kill_tick=next((h['tick'] for h in priced if h['lethal']),None),
                mean_distance=mean(distances), near_fraction=mean(d<100 for d in distances),
                attempts=sum(i['Fire'] for i in run['inputs'][spec['actor']]))


def score(rows, plans, prefix=""):
    expected = {prefix+key(s):s for s in plans}
    require(len(rows)==len(plans)==len(expected) and {r['trial'] for r in rows}==set(expected),'missing or duplicate trial')
    require(len({s['actors'][s['actor']]['profile'] for s in plans})==1, 'mixed policies')
    require(len({(r['build'],r['config'],r['cohort'],r['guid'],r['tier']) for r in rows})==1,'mixed cohort')
    require(len({json.dumps(s.get('fixture'), sort_keys=True) for s in plans})==1, 'mixed fixtures')
    require(not plans[0].get('fixture',{}).get('durable'), 'durable diagnostic cannot be scored')
    pairs = defaultdict(lambda:defaultdict(dict))
    for r in rows:
        s = expected[r['trial']]
        require(r.get('fixture')==s.get('fixture'),'fixture mismatch')
        require(all(r[k]==s[k] for k in ('scenario','seed','leg','ability','tier','config')) and
                r['cohort']=='bot' and r['guid']==s['actors'][s['actor']]['guid'] and r['complete'] and r['schema']==1 and
                r['seconds']==SCENES[r['scenario']][1] and r['planned_ticks']==r['seconds']*60 and
                0<r['elapsed_ticks']<=r['planned_ticks'], 'incompatible row')
        values = [r[k] for k in ('damage','healing','absorbed','utility','cost')]
        require(all(type(x) in (float,int) and math.isfinite(x) and x>=0 for x in values),'invalid HP')
        values = [Fraction(str(x)) for x in values]
        pairs[r['scenario']][r['seed']][r['leg']] = (sum(values[:4])-values[4])/int(r['seconds'])
    require(set(pairs)==set(SCENES),'missing scenario')
    rates = {}
    for scene,group in pairs.items():
        require(all(set(v)=={'A','B'} for v in group.values()),'missing mirrored leg')
        rates[scene] = [mean(v.values()) for v in group.values()]
    contributions = {k:mean(v)*SCENES[k][0]/100 for k,v in rates.items()}
    total = sum(contributions.values())*1000/6
    contributions = {k:float(v) for k,v in contributions.items()}
    rates = {k:list(map(float,v)) for k,v in rates.items()}
    rng = random.Random(42)
    noise = min(map(len,rates.values()))<2
    interval = None
    if not noise:
        estimates = sorted(math.fsum(mean(rng.choices(v,k=len(v)))*SCENES[k][0]/100
                                     for k,v in rates.items())*1000/6 for _ in range(2000))
        interval = [estimates[49],estimates[1949]]
    incomplete = 'fixture' in plans[0] or any(r['unpriced'] for r in rows)
    status = ('incomplete' if incomplete else 'informational' if rows[0]['tier']<3 else
              'pass' if 990<=total<=1010 else 'fail')
    return dict(reference='v1 provisional 6 HP/s', contributions_hp_s=contributions, score=float(total),
                pairs={k:len(v) for k,v in rates.items()}, budget=status, bootstrap95=interval,
                early=sum(r['early'] for r in rows), evidence='inconclusive' if incomplete or
                min(map(len,rates.values()))<10 or interval[1]-interval[0]>20 else 'estimated')


def report(out, check=False, partial=False):
    manifest = json.loads((out/'manifest.json').read_text())
    plans = manifest['plans']
    require(manifest['schema']==1 and manifest['cohort']=='bot' and plans,'invalid manifest')
    rows = []
    for spec in plans:
        validate(spec)
        trial = out/key(spec)
        raw = (trial/'result.json').read_bytes()
        marker = json.loads((trial/'complete.json').read_text())
        require(marker['sha256']==hashlib.sha256(raw).hexdigest(),'corrupt trial')
        record = json.loads(raw)
        row = record['row']
        if manifest['trace']:
            recomputed = summary(record,spec)
            recomputed['trial'] = manifest['run_id']+'-'+recomputed['trial']
            require(all(row[k]==v for k,v in recomputed.items()),'trace disagrees with summary')
        rows.append(row)
    result = None if partial else score(rows,plans,manifest['run_id']+'-')
    telemetry = out/'telemetry.jsonl'
    if telemetry.exists():
        require([json.loads(line) for line in telemetry.read_text().splitlines()]==rows,
                'telemetry differs from verified trial results')
    else:
        tmp = out/'telemetry.tmp'
        tmp.write_text(''.join(json.dumps(r,allow_nan=False)+'\n' for r in rows))
        tmp.replace(telemetry)
    with (out/'trials.csv').open('w') as stream:
        writer = csv.DictWriter(stream,fieldnames=rows[0])
        writer.writeheader()
        writer.writerows(rows)
    if partial:
        print(f"{len(rows)} trials written to {out}. Partial scenario coverage.")
        return
    attempted = sum(r['attempts'] for r in rows)
    result['coverage'] = dict(confirmed=sum(r['casts'] for r in rows),attempts=attempted,
                              unowned_loss=sum(r['unowned_loss'] for r in rows),
                              unattributed=sum(r['unattributed'] for r in rows),
                              censored_fraction=mean(r['kill_tick'] is None for r in rows))
    result['scenarios'] = {}
    for scene, (weight, seconds, *_) in SCENES.items():
        subset = [r for r in rows if r['scenario']==scene]
        casts = sum(r['casts'] for r in subset)
        generated = sum(r['generated'] for r in subset)
        result['scenarios'][scene] = dict(
            weight=weight, seconds=seconds, trials=len(subset),
            mean_distance=mean(r['mean_distance'] for r in subset),
            close_fraction=mean(r['near_fraction'] for r in subset),
            mean_survival_seconds=mean(r['survival_ticks']/60 for r in subset),
            early_fraction=mean(r['early'] for r in subset),
            impacts_per_cast=sum(r['hits'] for r in subset)/casts if casts else None,
            useful_healing=sum(r['healing'] for r in subset),
            shield_utilization=sum(r['absorbed'] for r in subset)/generated if generated else None)
    result['calibration'] = ['Inspect exposure and survival before changing the HP reference.'
                             if result['early'] else 'Compare hit rates against a human cohort before tuning.',
                             'Healing conversion and control utility remain uncalibrated.']
    for name,stats in result['scenarios'].items():
        if stats['early_fraction']>.5:
            result['calibration'].append(f'{name} ended early in most trials. Compare a durable target before changing damage.')
        if name=='ranged' and stats['mean_distance']<300:
            result['calibration'].append('Ranged trials closed below 300 px on average. Test a kiting reference separately.')
    result.update(trials_per_minute=60*len(rows)/sum(r['wall_seconds'] for r in rows),
                  peak_peer_sum_kib=max(r['peak_kib'] for r in rows))
    result['invalid_trials'] = 0  # Incomplete batches fail before a score can be issued.
    save(out/'report.json',result)
    message = f"{rows[0]['ability']} tier {rows[0]['tier']} {result['score']:.3f} ({result['budget']}). Evidence {result['evidence']}."
    message += f"\n{result['early']} of {len(rows)} trials ended early. Weighted HP/s contributions\n"
    message += '\n'.join(f"{name:<10} {value:.3f}" for name,value in result['contributions_hp_s'].items())
    print(message)
    (out/'report.txt').write_text(message+'\n')
    return (2 if result['budget']=='incomplete' else int(result['budget']=='fail')) if check else 0
