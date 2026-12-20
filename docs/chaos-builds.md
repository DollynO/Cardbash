# Chaos builds

Open the deck builder, add an attack and any of the new items, save the deck, and select it in the lobby. Items never take ability slots. The six keystones are Glass Cannon, One Punch, Machine Gun, Living Titan, Spell Overload and Petrified Blood. Combine them freely. More deck copies increase offer weight. Repeated picks persist across rounds and can exceed the number of copies in the deck.

## Starting pools

| Build | Cards | First picks to look for |
| --- | --- | --- |
| Glass Cannon | Meteor ×2, Blink, Fireball, Glass Cannon ×2, One Punch, Multishot | Meteor, Glass Cannon, One Punch. Add Blink before another Glass Cannon leaves you at 25 HP. |
| Living Titan | Consecrated Slash ×2, Grappling Hook, Life Armour ×3, Living Titan, Titanic Strength, Giant's Reach, Immortal Flesh | Slash, Titan, Strength. Life Armour now adds 75 HP per pick. Reach turns size into a wider slash. |
| Projectile Hell | Fireball ×2, Ric-O-Spam, Multishot ×2, Spell Overload, Recursive Ammunition, Combustion, Infernal Core, Flamespit, Conductor | Fireball, Multishot, Spell Overload. A second Multishot gives 10 shots per cast. Three Overloads bring that to 15. Add Combustion and Infernal Core to start Burn chains. |
| Retaliation | Soul Harvest ×2, Fire Slash, Petrified Blood, Frenzy, Pain to Power, Bloodlust, Blood Nova, Thorn King, Overflow | Soul Harvest, Petrified Blood, Pain to Power. Use the extra casts to heal through the debt. Thorn King only returns immediate loss. |

**Escalating Draft** is optional. Its suggested score target is 200. Edit the score box to override it. The picks per round are 4, 3, 3, 4, 4, 5, 5 and then 6 indefinitely. Rounds 4 and 6 reserve one first-hand option for a keystone. When the deck has no eligible keystone, the server can offer an enabled catalog card for this hand. Picking it gives a normal item without editing the saved pool. The shared Chaos Draft rewards have their own switch.

Hover before picking to see the next stack value. The letter n means enabled copies. Look out for the recharge penalty on One Punch, the direct damage penalty on Machine Gun, and the loss of lifesteal on Immortal Flesh. Every 10 maximum life grants one extra melee damage per Titanic Strength. Damage bonuses multiply after the flat addition. A titan with three Life Armours reaches 480 HP, adds 48 damage per Strength and regenerates 38.4 HP/s per Immortal Flesh while injured.

Spell Overload repeats eligible attacks at half strength every 0.2 seconds. Copies 1–2 grant one repeat, 3–4 grant two, and 5–6 grant three. Each extra copy contributes half a repeat. Only complete repeats fire. Meteor spends all stored charges. The first lands at the aim point. Each additional impact samples a random point inside a disc with radius 115 pixels at the default 70-pixel impact radius. Both radii grow with Giant’s Reach. Each replay keeps the original landing positions.

## First-pick balance

One ordinary card targets **10 points**. One point buys two effective HP. A 20-life pick offsets one guaranteed half-strength repeat of a 40-damage spell. On a 16-damage Fireball, that same repeat adds eight damage. Multi-target hits, upgrades and repeated picks can far exceed the reference value. These estimates apply to the first pick in a compatible build. They impose no combat cap.

Run `python3 tools/playtest/card_balance.py` for the individual scores. The audit flags scores outside 8–12.5 points and requires a valuation for each entry in the ordinary ability and item catalogs. Round rewards and shared Chaos rules have separate acquisition conditions. Their existing strength is preserved. Hosts using custom prices in the old 40-point units can divide both their budget and prices by four to keep the same magnitude. Explicit raw overrides take precedence.

| Group | Model | Range | Mean |
| --- | --- | ---: | ---: |
| 24 abilities | 0.5 × expected effective HP per use × 5 seconds / recharge cycle | 8.67–10.83 | 9.82 |
| 53 items | 0.5 × marginal effective HP in a relevant exchange | 9.00–12.50 | 10.08 |

The model assumes 65% contact for standard melee and slower shots, 80% for fast shots, a 20-HP dodge for Blink and 2.4 seconds in IceStorm. Charging Beam includes channel time. Dark Edge assumes two Darkness stacks and Plagueburst two debuff stacks. Under the same assumptions 15 abilities were outside the band before tuning, with scores spanning 4–24.38.

An orb boosts 100 matching damage. A converter redirects damage toward a 40-point damage advantage. Armor and energy shield each mitigate three matching 20-damage hits. Crit Dagger gets 200 eligible damage over an extended fight. Bloodlust gets 100 damage while injured. The model discounts keystone penalties and estimates conditional opportunities such as extra targets, time spent regenerating and damage recovered during debt. Those opportunity counts and contact rates are tuning assumptions. Actual value depends on opponents, map and build.

The headless two-peer test drafts all 77 picks, checks replicated inventory and ability recharge values, then measures selected effects. Life Armour raised 100 HP to 120. Crit chance rose from 5% to 15%, global ailment chance to 20%, and armor and energy shield to 50 each. Direct hits dealt 16 for Fireball, 30 for Fire Slash, 38 for Lightning Strike and 28 for Consecrated Slash. With crit and ailments disabled, a 40-damage reference cast dealt 40, 60, 60, 80, 80 and 100 at zero through five Overloads. Both peers agreed on all nine Meteor centers at each of the 115 and 201.25 pixel spread settings.

## Implementation and tuning

- The item GUIDs, catalog entries, icons and primary values live in `Scripts/Items/Chaos.cs` and `Config/card_base_config.json`. The item parameter `power` holds the main factor, chance base, count, fraction or flat amount. Keep descriptions in sync when changing defaults.
- Secondary parameters such as size, movement, recharge, radius, debt installments, timing and spread live in `Scripts/Components/Inventory/ChaosCombat.cs`, `ChaosShots.cs`, `StatblockComponent.cs` and the stack summaries in `CardPresentation.cs`. Draft progression lives in `GameModeSettings.Draws`.
- Peer 1 resolves contacts through damage interception and mitigation before splitting immediate loss and debt. Debt uses the original source and bypasses mitigation. Healing only emits a pulse for actual recovery. Overheal can fund separate expiring shields.
- A cast has a shared budget object and independent branch histories. The defaults are depth 8, 512 secondary activations and a 1 ms scheduling slice per player per physics tick. One expensive operation can exceed the slice. Counts in the debug bridge report accepted work, ticks with ready work left, cycles, depth and capacity refusals, and peak queue length. These are per-player totals for the match. Recharge and ordinary attacks do not wait behind the item queue.
- Projectile volleys copy the aimed request and use Godot's existing multiplayer spawner. Repeats use the original area, melee or projectile descriptor. New activations share cast reward spending. Pulse damage is resolved individually. Only overlapping visual rings can be combined in a network batch.

## Reproduction

Build with `dotnet build CardBase.csproj`. Run each Python file from the repository root using `python3 tools/playtest/<file>`.

| File | Scenario |
| --- | --- |
| card_balance.py | Print first-pick scores and check the target range |
| balance_test.py | Score every pick, draft the roster and measure reference exchanges and Meteor spread |
| chaos_decks_test.py | Four saved-pool shapes through the first escalating round |
| chaos_test.py | Two-player Meteor, Titan, debt, mixed damage, reflection, Burn and volley checks |
| chaos_defense_test.py | Overlap, recharge rate, Pain to Power, Blink, Overflow and three stack spenders |
| chaos_geometry_test.py | Client and server outlines, melee range and passage clearance |
| chaos_repeat_test.py | Machine Gun, Meteor aim snapshots and repeated strikes |
| chaos_projectile_test.py | Native wall splits, piercing, lifetime and recursion |
| chaos_debt_test.py | Lethal final payment and posthumous kill credit with four players |
| chaos_reactions_test.py | Recursive shots, regeneration, Blood Nova and a three-player chain |
| escalating_test.py | Six rounds with shared Chaos Draft enabled and two decks without a keystone |
| chaos_load_test.py | Four headless players, baseline and stacked fire for at least 60 seconds each |

The load fixture uses low damage to keep all peers firing, a fixed projectile lifetime and an isolated UDP relay per client. Traffic is aggregate bidirectional IP bytes across the three remote peers. The editor bridge records elapsed time from the physics frame signal to its late physics callback on each server tick. This measures scene-tree work, excluding subsequent physics-engine and render work. It also samples Godot's physics process monitor after each input batch. Entity counts cover the ability spawn root. Queue peaks are measured at enqueue time.

## Local verification

The four-player fixture ran with Godot 4.7 Mono. Two peers fired repeated, splitting volleys with Combustion. Two carried stacked Titan, Thorn King, Immortal Flesh and Blood Nova. Damage was 0.1 per base Fireball, lifetime 2 seconds and recharge 0.45 seconds. The baseline used the same Fireball settings without items.

| Measure | Baseline | Stacked |
| --- | ---: | ---: |
| Input window | 60.04 s | 60.10 s |
| Host physics callbacks | 3,602 | 3,606 |
| Mean scene-tree tick | 0.396 ms | 6.09 ms |
| p95 scene-tree tick | 0.744 ms | 9.544 ms |
| Sampled engine physics monitor p95 | 16.22 ms | 31.68 ms |
| Peak spawned entities | 4 | 38 |
| Largest individual queue | 0 | 50 |
| Secondary activations accepted | 0 | 13,066 |
| Player ticks ending with due work left | 0 | 7,509 |
| Depth or capacity refusals | 0 | 0 |
| Approximate aggregate traffic | 66.5 kB/s | 787.2 kB/s |
| Entities remaining after settling | 0 | 0 |

Other local tests overlapped part of this run. Neither match stalled. The stacked run sustained 60 physics ticks per second on average. Individual slow frames and higher network demand remain relevant for busy arenas. These are local observations with four processes sharing one machine. They do not predict WAN capacity. Optimizations include batching pulse rings and keeping projectile outlines while a circular query proves the projectile is clear of terrain. Near a wall the original terrain clipping still runs. Each damage packet and each projectile collision remains separate.

### Regression record

- Both `dotnet build CardBase.csproj` and `dotnet build CardBase.csproj --configuration ExportRelease` passed without warnings after a fresh restore. No game export was built.
- `DOTNET_ROLL_FORWARD=Major dotnet run --project tools/session-tests` passed. The installed runtime is .NET 10 and the unit project targets .NET 8.
- Existing playtests passed for `stack_items_test.py`, `combo_test.py`, `ability_upgrades_test.py`, `round_rewards_test.py`, `smoke_test.py`, `four_peer_test.py`, `session_test.py` and `session_loss_test.py`. The unseeded combo and upgrade checks intermittently missed exact health expectations and passed on rerun. The new combat fixtures use fixed seeds and host configuration where needed.
- The dedicated session test exercises both draft settings, including a remote owner and observing client. The listen-server scenario checks six rounds, a stale submission, a reroll and temporary picks without changing either starting pool. A rendered two-peer match was inspected at draft and during the original 15-shot volley before Overload tuning. The peak-load fixture was headless.
- The four-player lethal debt case confirmed the 12th payment credited a dead attacker exactly once. Two-peer tests measured 500 Meteor damage with 25 caster HP, 480 Titan HP, 38.4 HP/s regeneration, a 48-point melee bonus, 350-pixel reach on both peers, and a 48-pixel passage. The recursive Fireball produced 14 descendants. A three-player fixture forced the Burn roll and observed secondary damage on both enemies.
