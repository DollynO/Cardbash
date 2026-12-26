"""Combat catalog and authoritative headless volley/strike checks."""
import json
from itertools import product
from math import isclose
from pathlib import Path

from chaos_test import DAGGER, Match, PlaytestManager, aim, cast, catalog, configure, draft, finish, ids, place, point, wait_for


def coverage():
    report = json.loads((Path(__file__).resolve().parents[2] / "docs/combat-coverage.json").read_text())
    assert {row["id"] for row in report} == catalog["abilities"].keys()
    slots = [(row["element"], row["primary"]) for row in report if row["core"]]
    assert len(slots) == len(set(slots))
    assert set(slots) == set(product("Physical Fire Ice Lightning Poison Darkness Holy".split(),
                                     "Projectile Melee Ray AoE Utility Defense".split()))
    for row in report:
        entry = catalog["abilities"][row["id"]]
        assert row["name"] == entry["displayName"] and row["tags"] == entry["tags"]
        assert row["upgrades"] == entry.get("upgrades")
    assert "Supersonic" not in ids
    assert [catalog["balance"]["durability" + e] for e in
            "Physical Fire Ice Darkness Poison Lightning Holy".split()] == [70, 60, 50, 40, 30, 20, 10]
    print("PASS coverage and tier mapping", flush=True)


class BoundMatch(Match):
    def choose(self, instance, guid):
        target = {ids["Railgun"]: ids["Ice Arrow"], ids["Deflection"]: ids["Fire Slash"],
                  ids["Power Attack"]: ids["Fire Slash"]}.get(guid)
        if not target:
            return super().choose(instance, guid)
        wait_for(lambda: guid in self.hand(instance))
        self.command(instance, "choose_card", dict(guid=guid, target=target))


def compression(match):
    ice = ids["Ice Arrow"]
    configure(match, {ice: {"cooldown": 2, "baseDamage": 100, "params": {"projectileSpeed": 100,
                        "projectileScaleX": 1, "projectileScaleY": 1, "projectileReach": 1500}}})
    picks = tuple(ids[n] for n in ("Ice Arrow", "Railgun", "High Caliber", "Reinforced Bullets", "Shotgun",
                                   "Multishot", "Compression"))
    # Select only cards currently offered. Hands contain at most five distinct cards.
    from smoke_test import start_peers
    peers = (match.host, match.client)
    start_peers(match.command, peers, [dict(team=i, cards=dict.fromkeys(picks, 1)) for i in range(2)], len(picks), 100, [None])
    remaining = [list(picks), list(picks)]
    for _ in picks:
        for i, peer in enumerate(peers):
            pick = wait_for(lambda: next((p for p in remaining[i] if p in match.hand(peer)), None))
            match.choose(peer, pick)
            remaining[i].remove(pick)
    wait_for(lambda: match.command(match.client, "state")["phase"] == "Combat")
    caster = match.command(match.client, "state")["peer_id"]
    place(match, caster, 2000)
    place(match, 1, 2700)
    aim(match, match.client, point(2700))
    cast(match, match.client, ice, point(2700), 75)
    shots = wait_for(lambda: match.command(match.host, "state")["shots"])
    assert len(shots) == 1, shots
    for key, value in dict(Durability=208, speed=200, strength=2.85, size=1.6).items():
        assert isclose(shots[0][key], value, rel_tol=.001), shots
    assert shots[0]["RemainingReach"] <= 975
    assert isclose(match.player(match.host, caster)["abilities"][0]["max_cooldown"], 2.6, rel_tol=.001)
    remote = wait_for(lambda: match.command(match.client, "state")["shots"])
    assert len(remote) == 1 and remote[0]["Durability"] == 208
    print("PASS compressed charged volley", shots, flush=True)
    finish(match)


def clash(match):
    fire, ice = ids["Fireball"], ids["Ice Arrow"]
    configure(match, {k: {"cooldown": .1, "params": {"projectileSpeed": 150}} for k in (fire, ice)})
    caster = draft(match, (fire, ids["Rage"]), (ice, ids["Rage"]))
    place(match, caster, 2500)
    aim(match, match.host, point(2500))
    aim(match, match.client, point(2000))
    cast(match, match.host, fire, point(2500))
    cast(match, match.client, ice, point(2000))
    wait_for(lambda: match.player(match.client, 1)["rage"] == 1)
    shots = match.command(match.host, "state")["shots"]
    assert len(shots) == 1 and shots[0]["Durability"] == 10, shots
    wait_for(lambda: any(s["Durability"] == 10 for s in match.command(match.client, "state")["shots"]))
    wait_for(lambda: match.player(match.client, 1)["rage"] == 0)
    print("PASS swept interception, surviving durability and replicated Rage expiry", flush=True)
    finish(match)


def strike(match, reflect):
    slash, fire = ids["Fire Slash"], ids["Fireball"]
    configure(match, {slash: {"cooldown": .1, "params": {"radius": 265, "activationTime": .15}},
                      fire: {"baseDamage": 40, "cooldown": .1, "baseAilmentChance": 0,
                             "params": {"projectileSpeed": 160}}})
    caster = draft(match, (slash, ids["Rage"], ids["Deflection" if reflect else "Shockwave"]),
                   (fire, ids["Ghost Bullets" if not reflect else "Regeneration"], ids["Healing"]))
    place(match, caster, 2450)
    aim(match, match.host, point(2450))
    aim(match, match.client, point(2000))
    cast(match, match.client, fire, point(2000))
    wait_for(lambda: any(s["RemainingReach"] < 1250 for s in match.command(match.host, "state")["shots"]))
    aim(match, match.host, point(2450), ["Ability1"])
    if reflect:
        for peer in (match.host, match.client):
            wait_for(lambda: any(s["owner"] == 1 for s in match.command(peer, "state")["shots"]))
        shot = match.command(match.host, "state")["shots"][0]
        assert shot["Durability"] == 30 and shot["strength"] == .5, shot
        assert match.player(match.client, 1)["rage"] == 0
    else:
        wait_for(lambda: match.player(match.client, 1)["rage"] == 1)
        assert not match.command(match.host, "state")["shots"]
    assert match.player(match.host, 1)["health"] == 100
    print("PASS strike", "deflection" if reflect else "ghost clear", flush=True)
    finish(match)


def power(match):
    slash = ids["Fire Slash"]
    configure(match, {slash: {"cooldown": 2, "baseDamage": 30, "baseAilmentChance": 0, "params": {"radius": 200}}})
    caster = draft(match, (ids["Healing"], ids["Regeneration"], ids["Barrier"], DAGGER),
                   (slash, ids["Power Attack"], ids["Shockwave"], DAGGER))
    place(match, caster, 2270)
    match.command(match.client, "swap_ability", dict(source=1, target=3))
    aim(match, match.client, point(2000))
    cast(match, match.client, slash, point(2000), 75)
    match.command(match.host, "wait", {"frames": 80})
    metrics = match.command(match.host, "combat_metrics")
    assert any(isclose(c["Damage"], 78, abs_tol=.01) for p in metrics for c in p["Casts"].values()), metrics
    print("PASS 60 strike + 18 wave after slot swap", flush=True)
    finish(match)


def comparison(match, opener):
    fire = ids["Fireball"]
    configure(match, {fire: {"cooldown": .2, "baseAilmentChance": 0, "params": {"projectileSpeed": 450}},
                      ids[opener]: {"cooldown": .2, "baseAilmentChance": 0}})
    caster = draft(match, (ids[opener], ids["Rage"], ids["Shockwave"], DAGGER),
                   (fire, ids["Multishot"], ids["Shotgun"], DAGGER))
    place(match, caster, 2310)
    aim(match, match.host, point(2310))
    aim(match, match.client, point(2000))
    match.command(match.host, "wait", {"frames": 30})
    aim(match, match.client, point(2000), ["Ability1"])
    aim(match, match.host, point(2310), ["Ability1"])
    match.command(match.host, "wait", {"frames": 85})
    metrics = match.command(match.host, "combat_metrics")
    player = next(p for p in metrics if p["PlayerId"] == 1)
    record = next(c for c in player["Casts"].values() if c["Ability"] == opener)
    assert record["Strikes"] == 1 and not player["DiedBeforeMelee"], metrics
    assert record["Clears"] == (4 if opener == "Fire Slash" else 0), metrics
    assert isclose(record["Damage"], 9 if opener == "Fire Slash" else 23.4, abs_tol=.01), metrics
    print(opener, json.dumps(metrics), flush=True)
    finish(match)


def bypass(match, ghost):
    fire = ids["Fireball"]
    configure(match, {fire: {"cooldown": .15, "baseDamage": 10, "baseAilmentChance": 0, "params": {"projectileSpeed": 230}}})
    caster = draft(match, (fire, ids["Rage"], DAGGER), (fire, ids["Ghost Bullets" if ghost else "Rage"], DAGGER))
    place(match, caster, 2550)
    aim(match, match.host, point(2550))
    aim(match, match.client, point(2000))
    match.command(match.host, "wait", {"frames": 30})
    aim(match, match.host, point(2550), ["Ability1"])
    aim(match, match.client, point(2000), ["Ability1"])
    for peer in (match.host, match.client):
        shots = wait_for(lambda: (v if len(v := match.command(peer, "state")["shots"]) == 2 else None))
        assert sorted(s["Durability"] for s in shots) == [1 if ghost else 60, 60], shots
    wait_for(lambda: not match.command(match.host, "state")["shots"])
    for peer in (match.host, match.client):
        for pid in (1, caster):
            wait_for(lambda: match.player(peer, pid)["health"] == (90 if ghost else 100))
            assert match.player(peer, pid)["rage"] == (0 if ghost else 1)
    print("PASS ghost bypass" if ghost else "PASS equal-durability tie", flush=True)
    finish(match)


def sonic(match):
    fire = ids["Fireball"]
    configure(match, {fire: {"cooldown": .2, "baseDamage": 20, "baseAilmentChance": 0, "params": {"projectileSpeed": 150}}})
    speed = ids["Projectile Speed"]
    caster = draft(match, (fire, speed, DAGGER, speed), (ids["Healing"], ids["Barrier"], ids["Healing"], ids["Barrier"]))
    place(match, caster, 2090)
    aim(match, match.host, point(2090))
    cast(match, match.host, fire, point(2090))
    match.command(match.host, "wait", {"frames": 50})
    metrics = match.command(match.host, "combat_metrics")
    assert any(isclose(c["Damage"], 24, abs_tol=.01) for p in metrics for c in p["Casts"].values()), metrics
    print("PASS one Supersonic pulse plus impact", flush=True)
    finish(match)


if __name__ == "__main__":
    coverage()
    manager = PlaytestManager()
    try:
        match = BoundMatch(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)))
        sonic(match)
        bypass(match, False)
        bypass(match, True)
        power(match)
        comparison(match, "Fire Slash")
        comparison(match, "Flicker")
        strike(match, True)
        strike(match, False)
        clash(match)
        compression(match)
    finally:
        manager.stop()
