"""Integration check for every stock item and the catalog's companion fixture."""
from combo_test import draft, finish
from lifecycle import LocalPeers
from smoke_test import Match, wait_for
from trials import CARDS, ITEMS


def run():
    manager = LocalPeers()
    try:
        peers = [manager.launch(True, False, seed=42)['instance_id'] for _ in range(2)]
        match = Match(manager.request, *peers)
        items = list(ITEMS.values())
        for start in range(0,len(items),10):
            client = draft(match, [CARDS['Fire Slash']])
            for i, pid in enumerate((1, client)):
                group = items[start+i*5:start+i*5+5]
                match.command(match.host,'equip_build',dict(player_id=pid,items=group,companion=CARDS['Fireball']))
                for observer in peers:
                    def ready():
                        player = match.player(observer,pid)
                        return (sorted(player['inventory'])==sorted(group)
                                and {a['guid'] for a in player['abilities']}=={CARDS['Fire Slash'],CARDS['Fireball']})
                    wait_for(ready)
            print('PASS replicated fixtures through item',min(start+10,len(items)),flush=True)
            finish(match)
    finally:
        manager.stop()


if __name__ == '__main__':
    run()
