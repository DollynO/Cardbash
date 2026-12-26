"""Play one deterministic combat sequence per build. Each scenario starts a fresh match."""
import sys
from collections import Counter
from balance import builds
from chaos_test import (PlaytestManager, Match, ids, FIREBALL, METEOR, TITAN, draft, aim,
                        cast, point, wait_for, place, finish)
from combo_test import AGONY, CORRUPTION, PLAGUEBURST
from scaling_test import overrides


def scenario(match, name):
    attacks = {"Living Titan": (ids["Consecrated Slash"],),
               "Plague Lord": (CORRUPTION, AGONY, PLAGUEBURST),
               "Projectile Storm": (FIREBALL,)}.get(name, (METEOR,))
    overrides(match, {"abilities": {METEOR: {"baseDamage": 20, "baseAilmentChance": 0}}})
    caster = draft(match, attacks)
    command, host, client = match.command, match.host, match.client
    # The target has 500 Life and its normal milestone regeneration.
    items = [ids[n] for n in builds[name]]
    command(host, "equip_build", dict(player_id=1, items=[TITAN] * 4))
    command(host, "equip_build", dict(player_id=caster, items=items))
    wait_for(lambda: Counter(match.player(client, caster)["inventory"]) == Counter(items))
    wait_for(lambda: match.player(client, 1)["max_health"] == 500)
    active = match.player(host, caster)
    for key in ("max_health", "movement_speed", "armor", "crit_chance"):
        assert active[key] == match.player(client, caster)[key], (name, key)
    if name == "Living Titan":
        assert active["max_health"] == 125 and active["armor"] == 30
    elif name == "Glass Cannon":
        assert abs(active["max_health"] - 60) < .001
    elif name == "Pure Stat Monster":
        assert active["crit_chance"] == 41 and active["armor"] == 90
    if name == "Speed Demon":
        place(match, caster, 2160)
        aim(match, client, point(2000), ["MoveLeft"], 40)
        aim(match, client, point(2000))
    else:
        for attack in attacks:
            aim(match, client, point(2000))
            cast(match, client, attack, point(2000))
            command(host, "wait", {"frames": 35})
    command(host, "wait", {"frames": 60})
    target = match.player(host, 1)
    actor = match.player(host, caster)
    assert target["health"] < 500 or actor["chaos"]["Accepted"] > 0, (name, actor)
    assert not actor["chaos"]["Exhausted"]
    print(name, "max life", active["max_health"], "remaining", actor["health"],
          "target life", target["health"], "queued", actor["chaos"]["Accepted"], flush=True)
    finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        match = Match(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"]
                                         for _ in range(2)))
        for build in sys.argv[1:] or builds:
            scenario(match, build)
    finally:
        manager.stop()
