"""One real multiplayer session per trial. Actor indices follow join order."""
from concurrent.futures import ThreadPoolExecutor
import hashlib
import json
import math
from pathlib import Path
import time
import uuid

from lifecycle import PROJECT, LocalPeers
from smoke_test import FIREBALL, Match, prepare_peers, wait_for

# weight, seconds, enemies, allies, separation in world units
SCENES = dict(duel=(25,20,1,0,240), close=(15,15,1,0,65), ranged=(15,20,1,0,580),
              group=(15,30,3,0,220), extended=(10,60,2,0,300),
              burst=(10,10,1,0,260), team=(10,30,3,2,260))
CONFIG = (PROJECT / 'Config/card_base_config.json').read_bytes()
CATALOG = json.loads(CONFIG)
CARDS = {v['displayName']: k for k,v in CATALOG['abilities'].items()}
ITEMS = {v['displayName']: k for k,v in CATALOG['items'].items()}


def family(name, tier=3):
    tags = CATALOG['abilities'][CARDS[name]]['tags']
    if name == 'Mend':
        return 'heal'
    if name == 'Orbiting Ice Shard' and tier == 3:
        return 'orbit'
    for tag, kind in [('Passive', 'support'), ('Channeled', 'channel'), ('Teleport', 'movement'),
                      ('Melee', 'melee'), ('Movement', 'movement'), ('Projectile', 'shot'),
                      ('Primary:Defense', 'guard'), ('Self', 'melee'), ('Primary:Ray', 'ray'),
                      ('Position', 'area')]:
        if tag in tags:
            return kind
    raise ValueError(f'No input policy for {name}')


FAMILIES = {name: family(name) for name in CARDS}
PROFILES = ('balanced','aggressive','defensive','kiting','combo','support','stationary','random','scripted')


def save(path, data):
    tmp = path.with_suffix('.tmp')
    tmp.write_text(json.dumps(data, allow_nan=False))
    tmp.replace(path)


def plan(name, ability, tier, seed, leg, profile, reference='Fireball', opponent='balanced', durable=False):
    _, seconds, enemies, allies, distance = SCENES[name]
    actors = []
    for side, count in enumerate([1+allies, enemies]):
        for i in range(count):
            evaluated = not actors
            x = 2000 + (side-.5)*distance*(-1 if leg == 'B' else 1)
            actors.append(dict(team=side ^ (leg == 'B'), x=x, y=1000+80*(i-(count-1)/2),
                               guid=CARDS[ability if evaluated else reference],
                               family=family(ability if evaluated else reference,tier),
                               profile=profile if evaluated else opponent))
    if leg == 'B':
        actors.reverse()
    options = {}
    if reference!='Fireball' or opponent!='balanced' or durable:
        options['fixture'] = dict(reference=reference, opponent=opponent, durable=durable)
    return dict(**options, schema=1, scenario=name, ability=ability, tier=tier, seed=seed, leg=leg,
                actor=0 if leg=='A' else len(actors)-1, actors=actors, ticks=seconds*60,
                config=hashlib.sha256(CONFIG).hexdigest(), profile_version=1, map='default',
                mode='last_team_standing', arena_delay=120, hz=60, warmup=0,
                draft_seed=seed ^ 0x156F, gameplay_seed=seed, stop='elimination-or-budget')


def validate(spec):
    profile = spec['actors'][spec['actor']]['profile']
    options = spec.get('fixture',{})
    valid = (profile in PROFILES and type(spec['seed']) is int and 0<=spec['seed']<2**31-8
             and spec['tier'] in (1,2,3) and spec['leg'] in ('A','B')
             and options.get('opponent','balanced') in PROFILES
             and type(options.get('durable',False)) is bool)
    if not valid or spec != plan(spec['scenario'],spec['ability'],spec['tier'],spec['seed'],
                                 spec['leg'],profile,**options):
        raise ValueError('invalid plan or stale configuration')


def execute(spec, out, replay=None, trace=False, build=None):
    validate(spec)
    manager = LocalPeers(six_peer=True)
    try:
        peers = [manager.launch(True, False, seed=spec['draft_seed'], output_root=out)['instance_id']
                 for _ in spec['actors']]
        cmd = manager.request
        host = peers[0]
        match = Match(cmd, *peers[:2])
        ping = cmd(host, 'ping')
        save(Path(ping['user_data'])/'card_custom_config.json', {'balance':{'exhaustedPicks':0}})
        decks = [dict(team=a['team'], cards={a['guid']:8}) for a in spec['actors']]
        prepare_peers(cmd, peers, decks, [None]*(len(peers)-1))
        cmd(host, 'start_match', dict(cards_per_round=spec['tier'], arena_delay=spec['arena_delay']))
        for _ in range(spec['tier']):
            for peer,a in zip(peers,spec['actors']):
                match.choose(peer,a['guid'])
        for peer in peers:
            wait_for(lambda: cmd(peer,'state')['phase']=='Combat')
        ids = [cmd(p,'state')['peer_id'] for p in peers]
        for pid,a in zip(ids,spec['actors']):
            cmd(host,'place_player',dict(player_id=pid,position=dict(x=a['x'],y=a['y'])))
        durable = spec.get('fixture',{}).get('durable')
        actor = ids[spec['actor']]
        if durable:
            life = 'F1FCB766-E974-464D-9FA1-BB6506156E08'
            for pid in ids:
                if pid != actor:
                    cmd(host,'equip_build',dict(player_id=pid,items=[life]*20))
        if build:
            cmd(host,'equip_build',dict(player_id=actor, items=build['items'], companion=build['companion']))
        initial = cmd(host,'state')['players']
        for pid,a in zip(ids,spec['actors']):
            p = next(p for p in initial if p['id']==pid)
            if durable and pid!=actor and p['max_health']<=100:
                raise ValueError('durable target did not gain life')
            abilities = sorted(p['abilities'],key=lambda x:x['slot'])
            if build and pid==actor:
                if sorted(p['inventory'])!=sorted(build['items']):
                    raise ValueError(f"inventory mismatch: {p['inventory']}")
                if build['companion']:
                    extra = abilities.pop()
                    if extra['guid']!=build['companion'] or extra['level']+1!=spec['tier'] or extra['slot']!=2:
                        raise ValueError('missing companion ability')
            card, = abilities
            if (p['team']!=a['team'] or card['guid']!=a['guid'] or card['level']+1!=spec['tier']
                or card['stacks']!=0 or p['health']!=p['max_health']
                or math.dist([a['x'],a['y']], [p['position']['x'],p['position']['y']])>4):
                raise ValueError(f'fixture mismatch {a} {card} {p["team"]} {p["position"]}')
        if cmd(host,'arena')['obstructed']:
            raise ValueError('obstructed spawn')
        for i,(peer,a) in enumerate(zip(peers,spec['actors'])):
            args = dict(ticks=spec['ticks'], trace=trace, gameplay_seed=spec['gameplay_seed'],
                        seed=spec['seed']+(i if spec['leg']=='A' else len(peers)-1-i), profile=a['profile'],
                        family=a['family'], burst=spec['scenario']=='burst')
            params = CATALOG['abilities'][a['guid']].get('params',{})
            args.update(speed=params.get('projectileSpeed',0),reach=params.get('range') or params.get('projectileReach') or 900)
            if build and i==spec['actor']:
                args['charged'] = build['charged']
                if build['companion']:
                    other = CATALOG['abilities'][build['companion']]
                    params = other.get('params',{})
                    args['secondary'] = dict(family=family(other['displayName'],spec['tier']),
                                             speed=params.get('projectileSpeed',0),
                                             reach=params.get('range') or params.get('projectileReach') or 900)
            if replay:
                args['inputs'] = replay['inputs'][i]
            cmd(peer,'bot',args)
        def finished():
            result = cmd(host,'progress')
            return result if result['done'] else None
        result = wait_for(finished, spec['ticks']/60+10)
        inputs = [result.pop('inputs')]
        diagnostics = [result.pop('decisions')]
        for peer in peers[1:]:
            status = wait_for(lambda: state if (state:=cmd(peer,'progress'))['done'] else None)
            inputs.append(status['inputs'])
            diagnostics.append(status['decisions'])
        result['diagnostics'] = diagnostics
        if result['overflow'] or not result['samples']:
            raise ValueError('incomplete telemetry')
        peak_kib = 0
        for peer in peers:
            status = Path(f'/proc/{manager.get(peer).process.pid}/status').read_text()
            peak_kib += int(next(line.split()[1] for line in status.splitlines() if line.startswith('VmHWM:')))
        return dict(spec=spec, loadout=build, instances=peers, peak_kib=peak_kib, ids=ids, build=ping['build'], initial=initial, inputs=inputs,
                    metrics=cmd(host,'combat_metrics'), **result)
    finally:
        manager.stop()


def key(spec):
    return f"{spec['scenario']}-{spec['seed']}-leg{spec['leg']}-p{spec['actor']+1}"


def batch(out, specs, trace=False, workers=1):
    out.mkdir(parents=True, exist_ok=True)
    from analysis_report import summary
    path = out/'manifest.json'
    run_id = json.loads(path.read_text())['run_id'] if path.exists() else uuid.uuid4().hex
    manifest = dict(schema=1, run_id=run_id, cohort='bot', plans=specs, trace=trace,
                    assembly=hashlib.sha256((PROJECT/'.godot/mono/temp/bin/Debug/CardBase.dll').read_bytes()).hexdigest())
    if path.exists() and json.loads(path.read_text()) != manifest:
        raise ValueError('incompatible run directory')
    save(path,manifest)
    def measure(spec):
        trial = out/key(spec)
        trial.mkdir(exist_ok=True)
        record = trial/'result.json'
        marker = trial/'complete.json'
        if marker.exists():
            if json.loads(marker.read_text())['sha256'] != hashlib.sha256(record.read_bytes()).hexdigest():
                raise ValueError('corrupt result')
            return
        print(trial, flush=True)
        start = time.monotonic()
        try:
            result = execute(spec,trial,trace=trace)
            result['wall_seconds'] = time.monotonic()-start
            row = summary(result,spec)
            row['trial'] = run_id+'-'+row['trial']
            if 'fixture' in spec:
                row['fixture'] = spec['fixture']
            row.update(peak_kib=result['peak_kib'],wall_seconds=result['wall_seconds'])
            save(record,dict(row=row, **(result if trace else {})))
            save(marker,dict(sha256=hashlib.sha256(record.read_bytes()).hexdigest()))
            (trial/'failure.json').unlink(missing_ok=True)
        except Exception as error:
            save(trial/'failure.json',dict(error=str(error)))
            print('FAIL',error,flush=True)
    if workers == 1:
        for spec in specs:
            measure(spec)
    else:
        pool = ThreadPoolExecutor(max_workers=workers)
        try:
            list(pool.map(measure,specs))
        finally:
            pool.shutdown(cancel_futures=True)
    if not all((out/key(s)/'complete.json').exists() for s in specs):
        raise ValueError('incomplete batch, see failure.json')


def replay_trial(path, out):
    original = json.loads(path.read_text())
    if 'inputs' not in original:
        raise ValueError('replay requires --trace')
    spec = original['spec']
    if len(original['inputs']) != len(spec['actors']) or any(not commands for commands in original['inputs']):
        raise ValueError('missing replay inputs')
    if not original['samples'] or len(original['ids'])!=len(spec['actors']):
        raise ValueError('missing replay checkpoints')
    actual = execute(spec, out, original, build=original.get("loadout"))
    save(out/'result.json', actual)
    compare(original,actual)


def compare(original,actual):
    if actual['build'] != original['build']:
        raise ValueError('build mismatch')
    for a,b in zip(original['samples'],actual['samples']):
        if a['tick']!=b['tick']:
            raise ValueError(f"checkpoint tick {a['tick']} vs {b['tick']}")
        for i,(left,right) in enumerate(zip(original['ids'],actual['ids'])):
            old = next(p for p in a['players'] if p['id']==left)
            new = next(p for p in b['players'] if p['id']==right)
            for field,tolerance in dict(x=5,y=5,hp=.01,stacks=0).items():
                if abs(old[field]-new[field])>tolerance:
                    raise ValueError(f"tick {a['tick']} p{i+1}.{field}: {old[field]} vs {new[field]}")
    if len(original['samples'])!=len(actual['samples']):
        raise ValueError(f"missing checkpoint at tick {min(len(original['samples']),len(actual['samples']))*6}")
    if actual['elapsed'] != original['elapsed']:
        raise ValueError(f"elapsed ticks: {original['elapsed']} vs {actual['elapsed']}")
    if [h['loss'] for h in actual['hits']] != [h['loss'] for h in original['hits']]:
        raise ValueError('impact loss diverged')


def draft(out, seed, rounds):
    manager = LocalPeers()
    try:
        peers = [manager.launch(True,False,seed=seed,output_root=out)['instance_id'] for _ in range(2)]
        cmd = manager.request
        host = peers[0]
        match = Match(cmd,*peers)
        pool = [FIREBALL, CARDS['Shatter Strike'], CARDS['Consecrated Slash'], CARDS['Charging Beam']]
        match.start(1, {guid:4 for guid in pool}, points_to_win=1000)
        history = []
        for number in range(rounds):
            picks = {}
            def ready():
                for peer in peers:
                    if cmd(peer,'hud')['reward_offer']:
                        cmd(peer,'choose_reward',{'choice':0})
                    hand = match.hand(peer)
                    if hand:
                        pick = min(hand,key=lambda guid:pool.index(guid) if guid in pool else len(pool))
                        match.choose(peer,pick)
                        picks.setdefault(peer,[]).append(pick)
                return all(cmd(peer,'state')['phase']=='Combat' for peer in peers)
            wait_for(ready,30)
            for i,peer in enumerate(peers):
                state = cmd(peer,'state')
                first = min(match.player(peer,state['peer_id'])['abilities'],key=lambda a:a['slot'])
                cmd(peer,'bot',dict(ticks=10800,seed=seed+i+number,profile='aggressive',
                                     family=FAMILIES[first['name']],burst=False))
            wait_for(lambda: cmd(host,'progress')['done'],190)
            state = cmd(host,'state')
            if state['phase']=='Combat':
                raise ValueError('round timed out')
            history.append(dict(picks=picks,scores=state['scores'],phase=state['phase']))
            save(out/'draft.json',history)
            if state['phase']=='Results':
                break
    finally:
        manager.stop()
