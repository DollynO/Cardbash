"""Remote Railgun against a four-projectile attack and a late Rage refresh."""
from combat_rework_test import BoundMatch, PlaytestManager, aim, cast, configure, draft, finish, ids, place, point, wait_for


def dense(match):
    ice, spark = ids["Ice Arrow"], ids["Spark Bolt"]
    configure(match, {
        ice: {"cooldown": .2, "params": {"projectileSpeed": 160, "projectileScaleX": 2, "projectileScaleY": 2}},
        spark: {"cooldown": .2, "params": {"projectileSpeed": 320, "projectileReach": 900}}})
    client = draft(match, (spark, ids["Multishot"], ids["Shotgun"], ids["Healing"]),
                   (ice, ids["Railgun"], ids["Reinforced Bullets"], ids["Rage"]))
    place(match, client, 2330)
    aim(match, match.host, point(2330))
    aim(match, match.client, point(2000))
    cast(match, match.client, ice, point(2000), 75)
    aim(match, match.host, point(2330), ["Ability1"])
    for peer in (match.host, match.client):
        wait_for(lambda: match.player(peer, client)["rage"] == 4)
        shot = match.command(peer, "state")["shots"]
        assert len(shot) == 1 and shot[0]["Durability"] == 50 and shot[0]["owner"] == client, shot
    metrics = match.command(match.host, "combat_metrics")
    assert any(c["Interceptions"] == 4 for p in metrics for c in p["Casts"].values()), metrics
    print("PASS four interceptions, 130 → 50, same remaining owner and Rage on both peers", flush=True)
    finish(match)


def refresh(match):
    slash, fire = ids["Fire Slash"], ids["Fireball"]
    configure(match, {slash: {"cooldown": .25, "params": {"radius": 265, "activationTime": .1}},
                      fire: {"cooldown": .2, "params": {"projectileSpeed": 160}}})
    caster = draft(match, (slash, ids["Rage"]), (fire, ids["Shotgun"]))
    place(match, caster, 2390)
    aim(match, match.host, point(2390))
    aim(match, match.client, point(2000))
    for stacks in [3, 6]:
        cast(match, match.client, fire, point(2000))
        match.command(match.host, "wait", {"frames": 40})
        aim(match, match.host, point(2390), ["Ability1"])
        wait_for(lambda: match.player(match.client, 1)["rage"] == stacks)
        match.command(match.host, "wait", {"frames": 26})
    assert match.player(match.host, 1)["rage"] == 6
    wait_for(lambda: match.player(match.client, 1)["rage"] == 0)
    print("PASS shared Rage refresh and expiry", flush=True)
    finish(match)


def relentless(match):
    blink, slash = ids["Blink"], ids["Consecrated Slash"]
    configure(match, {blink: {"cooldown": 5}, slash: {"cooldown": .3, "baseDamage": 1,
                      "params": {"radius": 230, "angle": 180, "activationTime": .15}}})
    client = draft(match, (blink, slash, ids["Relentless"]), (ids["Healing"], ids["Barrier"], ids["Regeneration"]))
    # The first charge takes five seconds. Blink once then hit with overlapping arcs.
    cast(match, match.host, blink, point(2010))
    place(match, client, 2150)
    aim(match, match.host, point(2150))
    def cooldown(state):
        player = next(p for p in state["players"] if p["id"] == 1)
        return next(a for a in player["abilities"] if a["guid"] == blink)["cooldown"]
    before = match.command(match.host, "state")
    cast(match, match.host, slash, point(2150))
    match.command(match.host, "wait", {"frames": 30})
    after = match.command(match.host, "state")
    refund = cooldown(before) - cooldown(after) - (after["physics_frame"] - before["physics_frame"]) / 60
    assert abs(refund - .25) < .04, refund
    print("PASS one movement refund across overlapping arcs", flush=True)
    finish(match)


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        match = BoundMatch(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"] for _ in range(2)))
        relentless(match)
        dense(match)
        refresh(match)
    finally:
        manager.stop()
