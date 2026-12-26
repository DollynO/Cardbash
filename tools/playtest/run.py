"""Offline developer CLI. Legacy suites retain their own setup and assertions."""
import argparse
import json
import os
from pathlib import Path
import signal
import subprocess
import sys
import uuid

from lifecycle import PROJECT
from trials import SCENES, CARDS, ITEMS, FAMILIES, PROFILES, batch, plan, replay_trial, draft
from analysis_report import report

HERE = Path(__file__).resolve().parent
SUITES = {p.stem.removesuffix('_test'): [sys.executable, str(p.relative_to(PROJECT))]
          for p in sorted(HERE.glob('*_test.py'))}
SUITES.update(unit=[sys.executable, '-m', 'unittest', 'discover', '-s', 'tools/playtest'],
              sessions=['dotnet', 'run', '--project', 'tools/session-tests'])


def regression(suite, timeout):
    failed = False
    for name, cmd in SUITES.items():
        if suite not in ('all', name):
            continue
        print('+', *cmd, flush=True)
        try:
            child = subprocess.Popen(cmd, cwd=PROJECT, start_new_session=True)
        except FileNotFoundError:
            status = 'skip'
        else:
            try:
                status = 'fail' if child.wait(timeout) else 'pass'
            except subprocess.TimeoutExpired:
                status = 'timeout'
            finally:
                try:
                    os.killpg(child.pid, signal.SIGTERM)
                except ProcessLookupError:
                    pass
                try:
                    child.wait(timeout=4)
                except subprocess.TimeoutExpired:
                    os.killpg(child.pid, signal.SIGKILL)
                    child.wait()
        print(name, status, flush=True)
        failed |= status != 'pass'
    return int(failed)


def main():
    parser = argparse.ArgumentParser()
    commands = parser.add_subparsers(dest='command', required=True)
    commands.add_parser('list')
    commands.add_parser('audit-release')
    catalog = commands.add_parser('balance',help='Measure every ability and item against matched controls')
    catalog.add_argument('--cards',nargs='+',help='Optional subset of exact display names')
    catalog.add_argument('--scenarios',default='auto',help='auto, all or comma-separated scenario IDs')
    catalog.add_argument('--pairs',type=int,default=1)
    catalog.add_argument('--seed',type=int,default=42)
    catalog.add_argument('--tier',type=int,choices=(1,2,3),default=3)
    catalog.add_argument('--workers',type=int,choices=(1,2),default=1)
    catalog.add_argument('--trace',action='store_true')
    catalog.add_argument('--out',type=Path)
    reg = commands.add_parser('regression')
    reg.add_argument('--suite', choices=[*SUITES, 'all'], default='all')
    reg.add_argument('--timeout', type=int, default=300)
    for action in ('scenario','benchmark','draft','replay'):
        sub = commands.add_parser(action)
        sub.add_argument('--out',type=Path)
        if action=='replay':
            sub.add_argument('path',type=Path)
            continue
        sub.add_argument('--seed',type=int,default=42)
        if action=='draft':
            sub.add_argument('--rounds',type=int,choices=range(1,11),default=3)
            continue
        sub.add_argument('--tier',type=int,choices=(1,2,3),default=3)
        sub.add_argument('--ability',choices=FAMILIES,default='Fireball')
        sub.add_argument('--profile',choices=PROFILES,default='balanced')
        sub.add_argument('--trace',action='store_true')
        sub.add_argument('--reference',choices=FAMILIES,default='Fireball')
        sub.add_argument('--opponent',choices=PROFILES,default='balanced')
        if action=='scenario':
            sub.add_argument('--durable',action='store_true')
            sub.add_argument('name',choices=SCENES)
        else:
            sub.add_argument('--scenarios',default='all')
            sub.add_argument('--pairs',type=int,default=1)
            sub.add_argument('--workers',type=int,choices=[1,2],default=1)
    analyze = commands.add_parser('report')
    analyze.add_argument('path',type=Path)
    analyze.add_argument('--check',action='store_true')
    args = parser.parse_args()
    if args.command == 'list':
        print('Scenarios', *SCENES)
        for name, cmd in SUITES.items():
            print(name, *cmd)
        for name,guid in CARDS.items():
            print(name,guid,FAMILIES.get(name,'unsupported'))
        for name,guid in ITEMS.items():
            print(name,guid,'item')
    elif args.command=='balance':
        from catalog_balance import sweep
        return sweep(args)
    elif args.command == 'regression':
        if args.timeout <= 0:
            parser.error('timeout must be positive')
        return regression(args.suite, args.timeout)
    elif args.command == 'audit-release':
        from release_audit import audit
        return audit(PROJECT/'.godot/playtest'/('audit-'+uuid.uuid4().hex[:12]))
    elif args.command=='report':
        manifest = json.loads((args.path/'manifest.json').read_text())
        if 'comparisons' in manifest:
            from catalog_balance import rebuild_report
            return rebuild_report(args.path,manifest)
        return report(args.path,args.check)
    else:
        out = (args.out or PROJECT/'.godot/playtest'/uuid.uuid4().hex[:12]).resolve()
        print(out,flush=True)
        if args.command=='replay':
            return replay_trial(args.path,out)
        if not 0<=args.seed<=2147400000:
            parser.error('seed out of range')
        if args.command=='draft':
            return draft(out,args.seed,args.rounds)
        if args.command=='scenario':
            specs = [plan(args.name,args.ability,args.tier,args.seed,'A',args.profile,
                          args.reference,args.opponent,args.durable)]
        else:
            scenes = list(SCENES) if args.scenarios=='all' else args.scenarios.split(',')
            if not set(scenes)<=SCENES.keys() or len(set(scenes))!=len(scenes) or not 1<=args.pairs<=1000:
                parser.error('expected unique scenario names and 1..1000 pairs')
            specs = [plan(n,args.ability,args.tier,args.seed+i,leg,args.profile,args.reference,args.opponent)
                     for i in range(args.pairs) for n in scenes for leg in 'AB']
        batch(out,specs,args.trace,getattr(args,"workers",1))
        report(out,partial=args.command=='scenario' or len(scenes)!=len(SCENES))


if __name__ == '__main__':
    try:
        sys.exit(main())
    except (ValueError, KeyError, TypeError, OSError, RuntimeError, AssertionError) as error:
        print(f'Invalid run: {error}',file=sys.stderr)
        sys.exit(2)
