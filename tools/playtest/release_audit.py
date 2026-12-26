"""Audit the same exports used by the local packaging script, without publishing."""
import json
import os
from pathlib import Path
import runpy
import secrets
import socket
import subprocess
import time

from lifecycle import PROJECT

HERE = Path(__file__).parent
BANNED = ('playtestbridge','wallarena','castrecord','combatbot','cardbash.playtesting',
          'cardbash_playtest','place_player','prepare_player','combat_metrics','laya_policy',
          'tools/playtest','tools/session-tests','testnode.tscn','testnode.scn','test.tscn','.safetensors','profiles.json')


def clean(text):
    for word in BANNED:
        if word in text.lower():
            raise ValueError(f'export contains {word}')


def probe(binary, out, dedicated=False):
    with socket.socket() as sock:
        sock.bind(('127.0.0.1',0))
        port = sock.getsockname()[1]
    env = dict(os.environ,CARDBASH_PLAYTEST_TOKEN=secrets.token_hex(32),
               CARDBASH_PLAYTEST_ARTIFACTS=str(out/'screens'))
    for key in ('DATA','CONFIG','CACHE'):
        env[f'XDG_{key}_HOME'] = str(out/key)
    args = [f'--playtest-port={port}']
    log = out/'probe.log'
    if dedicated:
        log = out/'dedicated.log'
        args.insert(0,'--server')
        with socket.socket(socket.AF_INET,socket.SOCK_DGRAM) as reserved:
            reserved.bind(('127.0.0.1',0))
            game_port = reserved.getsockname()[1]
        policy = dict(bind='127.0.0.1',port=game_port,transportSlots=8,seats=2)
        (out/'server.json').write_text(json.dumps(policy))
        (out/'players.json').write_text(json.dumps({'test':secrets.token_hex(32)}))
        env['CARDBASH_CONFIG_DIR'] = str(out)
    with log.open('w') as stream:
        process = subprocess.Popen([binary,'--headless','--audio-driver','Dummy','--quit-after','180',
                                    '--max-fps','60','--',*args],
                                   env=env,stdout=stream,stderr=subprocess.STDOUT)
        try:
            start = time.monotonic()
            while process.poll() is None:
                with socket.socket() as sock:
                    if sock.connect_ex(('127.0.0.1',port))==0:
                        raise ValueError('release opened bridge')
                if time.monotonic()-start>20:
                    raise TimeoutError('release startup')
                time.sleep(.05)
        finally:
            if process.poll() is None:
                process.kill()
                process.wait()
    if process.returncode or 'ERROR:' in log.read_text() or 'PLAYTEST_READY' in log.read_text() or (out/'screens').exists():
        raise ValueError(f'release startup failed, see {log}')


def audit(out):
    out.mkdir(parents=True,mode=0o700)
    release = runpy.run_path(str(PROJECT/'cardbash'))
    export = release['export']
    export.__globals__['OUT'] = out
    engine = release['editor']()
    empty = out/'empty'
    empty.mkdir()
    (empty/'project.godot').write_text('config_version=5\n')
    print(out,flush=True)
    for windows in (False,True):
        folder = export(out,windows)
        binary = folder/('CardBash.exe' if windows else 'CardBash.x86_64')
        pack = binary if windows else binary.with_suffix('.pck')
        files = sorted(f for f in folder.rglob('*') if f.is_file())
        loose = '\n'.join(f'{f.relative_to(folder)} {f.stat().st_size}' for f in files)
        (out/(folder.name+'.files')).write_text(loose)
        clean(loose)
        dll, = folder.glob('data_*/CardBase.dll')
        data = dll.read_bytes()
        clean(data.decode('latin1'))
        clean(data.replace(b'\x00',b'').decode('latin1'))
        metadata = subprocess.check_output(['dotnet','run','--project',HERE/'metadata','--',dll],text=True)
        (out/(folder.name+'.metadata')).write_text(metadata)
        clean(metadata)
        resources = subprocess.check_output([engine,'--headless','--path',empty,'--script',HERE/'inspect_pack.gd',
                                             '--',pack],text=True,timeout=60)
        (out/(folder.name+'.resources')).write_text(resources)
        clean(resources)
        if 'Config/card_base_config.json' not in resources or 'Scenes/Main.' not in resources:
            raise ValueError('missing configuration or main scene')
        print(folder.name,len(data),'managed bytes',sum(f.stat().st_size for f in files),'total',flush=True)
        if not windows:
            probe(binary,out)
            try:
                probe(binary,out,dedicated=True)
            finally:
                (out/'players.json').unlink(missing_ok=True)
    print('Windows execution unverified')
