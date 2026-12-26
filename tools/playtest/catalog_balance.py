"""Matched Godot loadout experiments. One control may serve several cards."""
from concurrent.futures import ThreadPoolExecutor
import csv
import hashlib
import html
import json
import math
import random
from statistics import mean, median
import time

from lifecycle import PROJECT
from trials import CARDS, CATALOG, CONFIG, ITEMS, SCENES, execute, plan, save

# Drivers and supporting cards are held fixed in both legs and in the control.
ELEMENTS = dict(Fire='Fireball', Ice='Ice Arrow', Lightning='Spark Bolt',
                Physical='Siege Line', Holy='Radiant Lance', Darkness='Agony', Poison='Venom Dart')
DRIVERS = {
    'Fire Slash': ('Storm Spool', "Giant's Reach", 'Living Fortress', 'Rage', 'Shockwave',
                   'Deflection', 'Power Attack'),
    'Flicker': ('Aftershock', 'Relentless'),
    'Ice Arrow': ('Shaman Puppet', 'Railgun', 'Ailment Spread'),
    'Agony': ('Ailment Duration', 'Ailment Damage', 'Plague Engine', 'Endless Agony'),
    'Consecrated Slash': ('Barrier',),
    'Meteor': ('Area',),
    'Shatter Strike': ('Residual Energy',),
    'Stealth walk': ('Buff Duration',),
}
SUPPORT = {
    "Giant's Reach": ['Living Titan'], 'Living Fortress': ['Chest Armor'],
    'Arcane Conductor': ['EnergyCore'], 'Juggernaut': ['Chest Armor'],
    'Compression': ['Shotgun'], 'Critical Cascade': ['Crit Dagger']*4,
    'Crit Bonus': ['Crit Dagger']*4, 'Flamespit': ['Infernal Core'],
    'Blood Nova': ['Immortal Flesh'], 'Healing': ['Immortal Flesh'],
    'Overflow': ['Immortal Flesh'], 'Barrier': ['Immortal Flesh', 'Overflow'],
    'Ailment Spread': ['Shaman Puppet']*4, 'Residual Energy': ['Shaman Puppet']*4,
}
MULTI = {'Conductor', 'Execution Pyre', 'Ailment Spread', 'Explosive Hits', 'Plague Engine',
         'Recursive Ammunition', 'Critical Cascade', 'Blood Nova', 'Movement Trails'}


def context(name):
    """Return primary, secondary, items and enemy for a card and its matched control."""
    if name in CARDS:
        driver = 'Spark Bolt' if name == 'Fireball' else 'Fireball'
        return (name, driver, []), (driver, None, []), 'Fireball'
    card = CATALOG['items'][ITEMS[name]]
    driver = next((skill for skill, names in DRIVERS.items() if name in names), 'Fireball')
    support = SUPPORT.get(name, [])
    if name.endswith(' Orb'):
        driver = ELEMENTS[name.split()[0]]
    tags = card.get('tags', [])
    if 'Conversion' in tags:
        source = next(t[5:] for t in tags if t.startswith('From:'))
        target = next(t[3:] for t in tags if t.startswith('To:'))
        driver, support = ELEMENTS[source], [target+' Orb']
    companion = {'Residual Energy':'Ice Arrow', 'Relentless':'Fire Slash',
                 'Buff Duration':'Fireball'}.get(name)
    enemy = 'Siege Line' if name in ('Chest Armor','Juggernaut','Living Fortress') else 'Fireball'
    return (driver, companion, support+[name]), (driver, companion, support), enemy


def scenarios(name, selection):
    if selection == 'all':
        return list(SCENES)
    if selection != 'auto':
        return selection.split(',')
    if name in MULTI:
        return ['duel','group']
    if name in ('Mend','Sanctuary','Consecrated Slash','Dawn Ray','Barrier'):
        return ['duel','team']
    if name in ('Storm Spool','Swift Boots','Kinetic Impact','Projectile Speed','Movement Trails'):
        return ['duel','ranged']
    return ['duel']


def job(loadout, enemy, scene, seed, leg, tier):
    primary, companion, items = loadout
    build = dict(companion=CARDS[companion] if companion else None,
                 items=[ITEMS[n] for n in items], charged=bool({'Railgun','Power Attack'}.intersection(items)))
    return dict(spec=plan(scene,primary,tier,seed,leg,'balanced',reference=enemy),build=build)


def digest(value):
    return hashlib.sha256(json.dumps(value,sort_keys=True).encode()).hexdigest()


def schedule(names, selection, seed, pairs, tier):
    jobs, comparisons = {}, {}
    for name in names:
        equipped, control, enemy = context(name)
        comparisons[name] = []
        for scene in scenarios(name,selection):
            for number in range(seed,seed+pairs):
                for leg in 'AB':
                    keys = []
                    for loadout in (control,equipped):
                        experiment = job(loadout,enemy,scene,number,leg,tier)
                        code = digest(experiment)[:24]
                        jobs[code] = experiment
                        keys.append(code)
                    comparisons[name].append((scene,number,leg,*keys))
    return jobs, comparisons


def measure(run):
    spec, ids = run['spec'], run['ids']
    actor = ids[spec['actor']]
    initial = {p['id']:p for p in run['initial']}
    samples, hits, effects = run['samples'],run['hits'],run['effects']
    ticks = run['elapsed']
    if (run['overflow'] or not 0 < ticks <= spec['ticks'] or len(ids)!=len(spec['actors'])
            or len(set(ids))!=len(ids) or set(ids)!=initial.keys()
            or [s['tick'] for s in samples]!=list(range(0,ticks,6))
            or any({p['id'] for p in s['players']}!=set(ids) for s in samples)):
        raise ValueError('incomplete host telemetry')
    allies = {i for i in ids if initial[i]['team']==initial[actor]['team']}
    enemies = set(ids)-allies
    dead = {h['target'] for h in hits if h['lethal']}
    if ticks<spec['ticks'] and not (allies<=dead or enemies<=dead):
        raise ValueError('combat stopped before elimination')
    # The host can already have reset the round by the time Python sees completion.
    # Combine the last in-combat HP sample with subsequent clamped HP changes.
    last = samples[-1]
    health = {p['id']:p['hp'] for p in last['players']}
    for h in hits:
        if h['tick']>last['tick']:
            health[h['target']] -= h['loss']
    for e in effects:
        if e['kind']=='heal' and e['tick']>last['tick']:
            health[e['target']] += e['useful']
    for pid in dead:
        health[pid] = 0
    if not all(math.isfinite(v) and v>=-.01 for v in health.values()):
        raise ValueError('inconsistent health accounting')
    casts = [e for e in effects if e['kind']=='cast' and e['actor']==actor]
    primary = spec['actors'][spec['actor']]['guid']
    own = [h for h in hits if h['actor']==actor and h['target'] in enemies]
    return dict(build=run['build'], ticks=ticks, early=ticks<spec['ticks'],
                hp_margin=sum(health[i] for i in allies)-sum(health[i] for i in enemies),
                win=int(enemies<=dead and not allies<=dead), death=int(actor in dead),
                damage=sum(h['loss'] for h in own), taken=sum(h['loss'] for h in hits if h['target']==actor),
                healing=sum(e['useful'] for e in effects if e['kind']=='heal' and e['target'] in allies),
                absorbed=sum(e['amount'] for e in effects if e['kind']=='absorbed' and e['actor']==actor),
                casts=len(casts), primary_casts=sum(e['guid']==primary for e in casts),
                primary_damage=sum(h['loss'] for h in own if h['guid']==primary and not h['item']),
                peak_kib=run['peak_kib'])


def load_results(out, jobs):
    results = {}
    for code,experiment in jobs.items():
        if code!=digest(experiment)[:24]:
            raise ValueError(f'Invalid job ID {code}')
        record = out/'trials'/code/'result.json'
        if record.exists():
            data = json.loads(record.read_text())
            if data['code'] != code or data['checksum'] != digest([experiment,data['metrics']]):
                raise ValueError(f'Corrupt sample {code}')
            results[code] = data['metrics']
        elif (record.parent/'failure.json').exists():
            results[code] = None
    if len({r['build'] for r in results.values() if r})>1:
        raise ValueError('Mixed game builds')
    return results


def run_trial(out, code, experiment, trace):
    folder = out/'trials'/code
    folder.mkdir(parents=True, exist_ok=True)
    record = folder/'result.json'
    started = time.monotonic()
    try:
        run = execute(**experiment, out=folder, trace=trace)
        for log in folder.glob('*/output.log'):
            if log.parent.name in run['instances'] and 'ERROR:' in log.read_text(errors='replace'):
                raise ValueError(f'Engine error in {log}')
        metrics = measure(run)
        metrics['seconds_wall'] = time.monotonic()-started
        if trace:
            save(folder/'trace.json',run)
        save(record,dict(code=code,metrics=metrics,checksum=digest([experiment,metrics])))
        (folder/'failure.json').unlink(missing_ok=True)
        return metrics
    except Exception as error:
        save(folder/'failure.json',dict(error=str(error)))
        print(f'Failed {code}: {error}',flush=True)
        return None


def interval(values):
    if len(values)<2:
        return None, None
    rng = random.Random(42)
    samples = sorted(mean(rng.choices(values,k=len(values))) for _ in range(1000))
    return samples[24], samples[974]


def evaluate(name, comparisons, results):
    ability = name in CARDS
    guid = (CARDS if ability else ITEMS)[name]
    equipped, control, enemy = context(name)
    scenes = sorted({c[0] for c in comparisons})
    missing = {code for *_,a,b in comparisons for code in (a,b) if not results.get(code)}
    row = dict(card=name,kind='ability' if ability else 'item',guid=guid,
               category=next(t[8:] for t in CATALOG['abilities'][guid]['tags'] if t.startswith('Primary:'))
               if ability else CATALOG['items'][guid]['category'],
               scenarios=', '.join(scenes),driver=control[0],support=', '.join(control[2]),
               companion=equipped[1],opponent=enemy,missing=len(missing),
               status='failed' if missing.intersection(results) else 'pending')
    if missing:
        return row
    if len({results[k]['build'] for *_,a,b in comparisons for k in (a,b)})!=1:
        raise ValueError('Different game builds within comparison')
    paired = {}
    actual = []
    for scene,seed,leg,a,b in comparisons:
        base,card = results[a],results[b]
        by_leg = paired.setdefault(seed,{}).setdefault(scene,{})
        if leg in by_leg:
            raise ValueError('duplicate mirrored leg')
        by_leg[leg] = (card['hp_margin']-base['hp_margin'])/SCENES[scene][1]
        actual.append(card)
    if any(set(group)!=set(scenes) or any(set(legs)!={'A','B'} for legs in group.values())
           for group in paired.values()):
        raise ValueError('missing mirrored leg or scene')
    weights = sum(SCENES[s][0] for s in scenes)
    # Bootstrap seeds as blocks, preserving the dependence between legs and scenarios.
    rates = [sum(SCENES[s][0]*mean(group[s].values()) for s in scenes)/weights for group in paired.values()]
    low, high = interval(rates)
    casts = sum(r['primary_casts'] for r in actual)
    status = 'small sample'
    if len(rates)>=10:
        status = 'positive' if low>0 else 'negative' if high<0 else 'uncertain'
    if ability and not casts:
        status = 'passive' if 'Passive' in CATALOG['abilities'][guid]['tags'] else 'no cast'
    baseline = [results[a] for _,_,_,a,_ in comparisons]
    return dict(row,status=status,pairs=len(rates),trials=len(actual),delta_hp_s=mean(rates),
                ci_low=low,ci_high=high,primary_casts=casts,casts=sum(r['casts'] for r in actual),
                mean_damage=mean(r['damage'] for r in actual),
                damage_delta=mean(r['damage'] for r in actual)-mean(r['damage'] for r in baseline),
                taken_delta=mean(r['taken'] for r in actual)-mean(r['taken'] for r in baseline),
                healing_delta=mean(r['healing'] for r in actual)-mean(r['healing'] for r in baseline),
                control_wins=sum(r['win'] for r in baseline),
                mean_primary_damage=mean(r['primary_damage'] for r in actual),
                mean_taken=mean(r['taken'] for r in actual),mean_team_healing=mean(r['healing'] for r in actual),
                mean_guard_absorbed=mean(r['absorbed'] for r in actual),
                wins=sum(r['win'] for r in actual),deaths=sum(r['death'] for r in actual),
                early=sum(r['early'] for r in actual),
                **{f'{s}_hp_s':mean(mean(g[s].values()) for g in paired.values()) for s in scenes})


def write_report(out, comparisons, results, manifest, cache=None):
    rows = []
    for name,matches in comparisons.items():
        if cache is not None and name in cache:
            row = cache[name].copy()
        else:
            row = evaluate(name,matches,results)
            if cache is not None and not row['missing']:
                cache[name] = row.copy()
        rows.append(row)
    rows.sort(key=lambda r:(r['kind'],r['scenarios'],-r.get('delta_hp_s',-math.inf)))
    # Compare against cards with the same control and scenario. Keep synergies in separate cohorts.
    groups = {}
    for row in rows:
        key = tuple(row[k] for k in ('kind','driver','opponent','support','scenarios'))
        if row['kind']=='item':
            key += (row['companion'],)
        groups.setdefault(key,[]).append(row)
    for cohort in groups.values():
        center = None
        if len(cohort)>=3 and all(not r['missing'] for r in cohort):
            center = median(r['delta_hp_s'] for r in cohort)
        for row in cohort:
            row['peer_count'] = len(cohort)
            if center is not None:
                row['vs_median_hp_s'] = row['delta_hp_s'] - center
    for row in rows:
        if row['missing']:
            row['review'] = 'Resume run'
        elif row['status']=='no cast':
            row['review'] = 'Check activation'
        elif row['pairs']<10:
            row['review'] = 'Collect more pairs'
        elif row['early']*2>row['trials']:
            row['review'] = 'Check early endings'
        elif 'vs_median_hp_s' in row:
            center = row['delta_hp_s']-row['vs_median_hp_s']
            row['review'] = ('Above peer median' if row['ci_low']>center else
                             'Below peer median' if row['ci_high']<center else 'Overlaps peer median')
        else:
            row['review'] = 'Check build synergy'
    completed = sum(not r['missing'] for r in rows)
    save(out/'report.json',dict(schema=1,completed=completed,total=len(rows),cards=rows,
                                settings=manifest['settings'],failed=[k for k,v in results.items() if not v]))
    tmp = out/'cards.tmp'
    with tmp.open('w',newline='') as stream:
        writer = csv.DictWriter(stream,fieldnames=list(dict.fromkeys(k for row in rows for k in row)))
        writer.writeheader()
        writer.writerows(rows)
    tmp.replace(out/'cards.csv')
    columns = dict(card='Card',kind='Type',category='Category',scenarios='Scenario',delta_hp_s='Δ HP/s',
                   vs_median_hp_s='vs median',ci_low='95% low',ci_high='95% high',status='Evidence',review='Review',primary_casts='Primary casts',
                   damage_delta='Δ dealt',taken_delta='Δ taken',healing_delta='Δ team heal',
                   wins='Wins',control_wins='Control wins',deaths='Deaths',early='Early ends',trials='Trials',driver='Control',support='Shared items')
    def cell(value):
        if value is None:
            return '–'
        return f'{value:.2f}' if isinstance(value,float) else html.escape(str(value))
    head = ''.join(f'<th>{label}</th>' for label in columns.values())
    body = ''.join('<tr>'+''.join(f'<td>{cell(row.get(k))}</td>' for k in columns)+'</tr>' for row in rows)
    settings = manifest['settings']
    page = f"""<!doctype html><meta charset="utf-8"><title>Cardbash balance</title>
<style>body{{font:15px system-ui;margin:2rem;color:#17233a;background:#fcfdff}}h1{{margin-bottom:0}}
p{{max-width:90ch;line-height:1.55}}table{{border-collapse:collapse;font-variant-numeric:tabular-nums}}
th,td{{padding:.55rem;white-space:nowrap;text-align:right}}td:first-child,th:first-child{{text-align:left;font-weight:bold}}
th{{background:#163450;color:white;position:sticky;top:0;cursor:pointer}}tr:nth-child(even){{background:#edf4f8}}
tr{{background:white}}tr:hover{{background:#fff0c1}}
td:first-child,th:first-child{{position:sticky;left:0;box-shadow:2px 0 3px #16203612}}
td:first-child{{background:inherit}}th{{z-index:2}}th:first-child{{z-index:3}}
td:nth-child(5){{font-weight:bold}}input{{padding:.6rem;margin-bottom:1rem;width:22em}}</style>
<h1>Cardbash · {completed} / {len(rows)} cards measured</h1>
<p>Tier {settings['tier']} · one item copy · {settings['pairs']} mirrored seed pair(s) per scenario · seed {settings['seed']}</p>
<p>Δ HP/s measures how much the card changed the final team HP lead compared with the same build without it,
divided by planned seconds. The median comparison requires three or more cards with matching control and scenarios. A positive contribution alone does not establish that a card is overpowered.
Damage and healing columns show per-fight mean differences versus control. Negative Δ taken means less damage received. Cast counts refer to the primary ability, including on item rows.
Item results include indirect effects and do not prove a specific proc fired. Small samples and uncast cards need more testing.</p>
<input placeholder="Filter cards, scenarios or status" oninput="for(const r of document.querySelectorAll('tbody tr'))r.hidden=!r.textContent.toLowerCase().includes(this.value.toLowerCase())">
<table><thead><tr>{head}</tr></thead><tbody>{body}</tbody></table>
<script>const body=document.querySelector('tbody');
document.querySelectorAll('th').forEach((h,i)=>h.onclick=()=>{{
 h.asc=!h.asc;let v=r=>r.cells[i].textContent;
 [...body.rows].sort((a,b)=>(h.asc?1:-1)*((Number(v(a))-Number(v(b)))||v(a).localeCompare(v(b)))).forEach(r=>body.append(r))
}})</script>"""
    tmp.write_text(page)
    tmp.replace(out/'report.html')
    return completed


def rebuild_report(out, manifest):
    settings = manifest['settings']
    if manifest['schema']!=1 or settings['config']!=hashlib.sha256(CONFIG).hexdigest():
        raise ValueError('Incompatible catalog or report version')
    names = list(manifest['comparisons'])
    jobs, comparisons = schedule(names,settings['scenarios'],settings['seed'],settings['pairs'],settings['tier'])
    if not names or digest([jobs,comparisons])!=digest([manifest['jobs'],manifest['comparisons']]):
        raise ValueError('Incomplete or incompatible comparison plan')
    completed = write_report(out,comparisons,load_results(out,jobs),manifest)
    print(f"{completed}/{len(names)} cards. Open {out/'report.html'}")
    return 0 if completed==len(names) else 2


def sweep(args):
    from runner import prepare
    names = args.cards or [*CARDS,*ITEMS]
    if len(CARDS)+len(ITEMS)!=len(CATALOG['abilities'])+len(CATALOG['items']) or CARDS.keys() & ITEMS.keys():
        raise ValueError('Catalog display names must be unique')
    if len(set(names))!=len(names) or not set(names)<=set(CARDS)|set(ITEMS):
        raise ValueError('Expected unique card names from run.py list')
    if args.scenarios not in ('all','auto'):
        scenes = args.scenarios.split(',')
        if not set(scenes)<=SCENES.keys() or len(set(scenes))!=len(scenes):
            raise ValueError('Expected unique scenario IDs, auto or all')
    if not 1<=args.pairs<=100 or not 0<=args.seed<=2147400000:
        raise ValueError('Expected 1..100 pairs and seed 0..2147400000')
    out = (args.out or PROJECT/".godot/playtest/balance").resolve()
    out.mkdir(parents=True,exist_ok=True)
    prepare(out)
    jobs, comparisons = schedule(names,args.scenarios,args.seed,args.pairs,args.tier)
    settings = dict(tier=args.tier,seed=args.seed,pairs=args.pairs,scenarios=args.scenarios,
                    trace=args.trace,config=hashlib.sha256(CONFIG).hexdigest(),
                    binary=hashlib.sha256((PROJECT/'.godot/mono/temp/bin/Debug/CardBase.dll').read_bytes()).hexdigest())
    manifest = dict(schema=1,settings=settings,jobs=jobs,comparisons=comparisons)
    if args.out is None:
        out = out/digest(manifest)[:16]
        out.mkdir(exist_ok=True)
    path = out/'manifest.json'
    if path.exists() and digest(json.loads(path.read_text()))!=digest(manifest):
        raise ValueError('Different build, config or sweep settings. Use a fresh --out directory.')
    save(path,manifest)
    print(f'{len(names)} cards, {len(jobs)} fights. Report: {out/"report.html"}',flush=True)
    results = {k:v for k,v in load_results(out,jobs).items() if v}
    def play(code):
        return run_trial(out,code,jobs[code],args.trace)
    pending = [code for code in jobs if code not in results]
    if pending:
        print(f'{len(pending)} fights remaining. Run the same command to resume.',flush=True)
    cache = {}
    completed = write_report(out,comparisons,results,manifest,cache)
    pool = ThreadPoolExecutor(max_workers=args.workers)
    try:
        for code,result in zip(pending,pool.map(play,pending)):
            results[code] = result
            completed = write_report(out,comparisons,results,manifest,cache)
            print(f'{len(results)}/{len(jobs)} fights · {completed}/{len(names)} cards',flush=True)
    finally:
        pool.shutdown(cancel_futures=True)
    print(f"Open {out/'report.html'}",flush=True)
    return 0 if completed==len(names) else 2
