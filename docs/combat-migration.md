# Combat migration and playtest handoff

The working tree started with 24 abilities and 85 items. All original ability GUIDs still resolve. [The coverage table](combat-coverage.json) lists the stable ID, display name, element, primary category, core flag, tags, upgrade text and reuse flag for each definition. Reused entries retain their original ID. The 19 existing representatives and 23 additions fill the 42 combinations. Soul Harvest, Snowball, Escape Jump, Agony and Plagueburst remain separate choices. The catalog now has 47 abilities and 89 items.

## Compatibility

- Local decks move Heavy Artillery to One Punch, Combustion to Explosive Hits, Thorn King to Thorns and Bloodlust to Lifesteal. Counts combine when both cards were present. Echo Hammer, Crooked Quiver and Titanic Strength drop out. Check the eight-card minimum before playing.
- One Punch keeps its 4× hit damage and 2.5× recharge time. Explosive Hits triggers Infernal Core. Thorns reflects 50% of health lost plus 25% of armor per copy on enemy ability hits.

- Decks still save card GUIDs and counts. No deck schema change or conversion is required. Existing upgrade indices still refer to the same tiers. Stealth walk now grants 10% movement speed before its 20% upgrade. Its break conditions remain in place.
- Existing abilities use their original factories. The new elemental entries use the configured primary category and native damage type. They share the two existing upgrade steps, adding one stored charge and then reducing recharge by 25%. They reuse existing icons, projectile animations and volume visuals.
- Loadouts and item bindings live in the match. The server validates the chosen ability GUID against equipped abilities at pick time. Swaps and round changes keep the binding. The game has no mid-match save format or normal replacement of an owned ability. Deck saves contain no active casts or bindings.
- Update all peers together. The pick RPC adds a target GUID, the owner runtime snapshot adds held charge, and ability volumes carry spawn durability. The host resolves projectile pairs and melee contact, then synchronizes removals, survivor durability, redirects and Rage.
- The previous collision layer was 8 for projectiles, with entity sweeps including projectile bodies by default. Pair contacts now use relative swept circles. Player and minion sweeps remain on layers 4 and 16. Melee checks the terrain-clipped polygon on activation. The hook remains a utility pull. Snowball applies slow and keeps separate growth and health. Neither receives the damage-only recharge penalty.
- Multishot still adds one shot and multiplies damage and applied DoT by 0.75 per copy. Shotgun still adds two and multiplies reach by 0.65 per copy. Compression uses the planned siblings. Repeats and impact descendants stay separate.

## Tuning

[Base configuration](../Config/card_base_config.json) stores durability by native element under the balance keys beginning with `durability`. The defaults from Physical through Holy are 70, 60, 50, 40, 30, 20 and 10 in descending order. Supersonic uses `sonicThreshold`, `sonicDamage` and `sonicRadius` with defaults 1.5, 0.2 and 80 px. The speed stat upgrade is required.

The eleven item entries expose their multipliers and applicable duration, radius, reach, speed and charge seconds. Gravity uses 140 px at base size and two units of pull per point of remaining durability. The initial Power Attack and Railgun hold time is one second. Rage grants 2% speed per destroyed projectile for a shared two seconds. New abilities use their own cooldown, base damage, ailment chance and action parameters. Timed contact rays are fixed lines, with repeated contacts for Heat Ray, Frost Ray and Acid Jet. Ice Wall intercepts hostile shots without blocking players.

## Checks

Build with `dotnet build CardBase.csproj`. Run each Python entry point with `python3 tools/playtest/<name>_test.py`.

| Check | Result |
| --- | --- |
| combat_rework | Passed catalog mapping, pulse and impact, ties, Ghost bypass, slot swap, charged strike and wave, clear, deflection, interception, Rage and Compression on two peers |
| interception | Passed overlapping-arc Relentless, charged Ice Arrow versus four Spark Bolts, shared Rage refresh and expiry |
| elemental_roster | Passed two-peer loadout traversal and cast inputs across the configured roster, including passive stack generation |
| smoke, ability_upgrades, stack_items, harvest_flicker, combo, four_peer, chaos_projectile | Passed. Smoke includes draft and deck checks. The alternating-pick upgrade fixture uses one draw of exhaustion and a fixed seed. Production exhaustion remains unchanged. |
| Rendered item_browser_test.gd | Passed multi-select, direction, result restoration and group traversal. Run Godot 4.7 .NET with `--path . --script tools/playtest/item_browser_test.gd`. Standalone exit reports the existing off-tree GlobalCardManager singleton. |

The full roster traversal checks loadout and inputs. It does not assert every new effect or every upgrade permutation. Additional manual coverage is needed for simultaneous terrain, entity and projectile contacts, conversions in both directions, deflected DoT with different owner stats, charge cancellation at frame boundaries, exact half-charge timing, Gravity on growing shots, and long multiplayer sessions under packet loss. No platform exports or dedicated-server lifecycle tests were run.

## Equal-investment scenario

The host aimed from 310 px away with one melee card, Rage and Shockwave. The client used Fireball, Multishot and Shotgun. Both received the same test-only Crit Dagger override to remove baseline random critical hits. The server recorded per-cast health loss including secondary effects. Each row represents one opening exchange.

| Opening | Damage taken before first melee hit | Death before melee | Direct melee contact | Cleared / deflected | Interceptions | Total damage dealt |
| --- | ---: | --- | --- | --- | ---: | ---: |
| Fire Slash | 0 | No | No | 4 / 0 | 0 | 9 from the wave |
| Flicker | 0 | No | Yes | 0 / 0 | 0 | 23.4 including the wave |

In the separate volley test, one fully charged reinforced Ice Arrow intercepted four Spark Bolts and retained 50 of 130 durability on both peers. These controlled exchanges do not establish comparative win rates. Use the host bridge command `combat_metrics` before the next round reset for further samples.
