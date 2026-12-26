"""Check aggregate inventory, milestone UI and volley scale on real peers."""
from chaos_test import (PlaytestManager, Match, FIREBALL, LIFE, TITAN, GLASS, ids,
                        draft, aim, cast, place, point, wait_for)
from stack_items_test import configure
from chaos_test import catalog


def check(match):
    host, client = match.host, match.client
    command = match.command
    configure(match, {FIREBALL: {"baseDamage": 20, "params": {"projectileSpeed": 230,
                                                              "projectileScaleX": 1, "projectileScaleY": 1}}})
    hook = ids["Grappling Hook"]
    caster = draft(match, (FIREBALL, hook))
    place(match, 1, 1500)

    def equip(*cards):
        command(host, "equip_build", dict(player_id=caster, items=cards))
        command(client, "wait", {"frames": 6})

    aim(match, client, point(2900))
    cast(match, client, hook, point(2900))
    for peer in (host, client):
        wait_for(lambda: any(pos["x"] > 2320 for pos in command(peer, "arena")["centers"]))
    print("PASS Grappling Hook travels on both peers")
    command(client, "wait", {"frames": 80})
    equip(TITAN, LIFE)
    for peer in (host, client):
        actor = match.player(peer, caster)
        assert abs(actor["visual_size"] - 1.925) < .001, actor
        assert actor["max_health"] == 212.5 and abs(actor["movement_speed"] - 90) < .001, actor
    hud = command(client, "hud")
    assert hud["speed"] == "90", hud["speed"]
    assert any("Regenerate" in detail and "size" in detail for detail in hud["milestones"]), hud["milestones"]

    equip(LIFE, GLASS, GLASS, ids["Fire Orb"], ids["Projectile Size"], ids["Projectile Size"], ids["Shotgun"])
    hud = command(client, "hud", {"inspect_damage": True})
    for name, effect in (("Life Armour", "25%"), ("Glass Cannon", "3.24"), ("Projectile Size", "50%")):
        slots = [slot for slot in hud["items"] if slot["name"] == name]
        assert len(slots) == 1 and slots[0]["stacks"] == "2" and effect in slots[0]["details"], slots
    text = hud["slot_details"][0]
    assert "Glass Cannon ×3.24" in text and "+56 Fire" in text and "81 Fire" in text, text
    assert "Glass Cannon ×3.24" in command(client, "hud")["slot_details"][0]
    assert abs(match.player(client, caster)["max_health"] - 81) < .001
    assert not hud["milestones"], hud["milestones"]
    aim(match, client, point(2800))
    cast(match, client, FIREBALL, point(2800))
    for peer in (host, client):
        scales = wait_for(lambda: values if len(values := command(peer, "hud")["projectile_scales"]) == 3 else None)
        assert all(abs(scale - 1.5) < 1e-5 for scale in scales), scales
    equip(*(ids[name] for name in ("Global Damage", "Machine Gun", "Multishot", "One Punch")))
    details = command(client, "hud", {"inspect_damage": True})["slot_details"][0]
    hover = command(client, "hud")["slot_details"][0]
    assert "Base [color=#ff897a]20 Fire" in hover and "139.73 Fire" in hover, hover
    for value in ("Base   [color=#ff897a]20 Fire", "Global damage ×1.15", "Machine Gun ×0.5", "Multishot ×0.75",
                  "One Punch ×4", "139.73 Fire"):
        assert value in details, details
    # The +8 round boon changes the base shared by Titan and Life Armour.
    command(host, "equip_build", dict(player_id=1, items=[TITAN, LIFE]))
    command(host, "eliminate_players", {"players": [1]})
    wait_for(lambda: command(host, "hud")["reward_offer"])
    command(host, "choose_reward", {"choice": 0})
    boons = wait_for(lambda: offer if len(offer := command(host, "hud")["reward_offer"]) > 3 else None)
    assert len(boons) == len(catalog["catchUp"]["FlatBoons"]), boons
    for name in ("Maximum Life", "Cooldown duration", "Global Damage", "Projectile Size", "Fire → Ice"):
        assert any(option["text"].startswith(name) for option in boons), name
    command(host, "choose_reward", {"choice": 0})
    for peer in (host, client):
        wait_for(lambda: abs(match.player(peer, 1)["max_health"] - 229.5) < .001)
    print("PASS +8 base Life scales with both bonuses")
    print("PASS grouped stacks, milestone removal, speed, damage attribution and equal 1.5× volley scales")


if __name__ == "__main__":
    manager = PlaytestManager()
    try:
        check(Match(manager.request, *(manager.launch(headless=True, build=False, seed=39)["instance_id"]
                                       for _ in range(2))))
    finally:
        manager.stop()
