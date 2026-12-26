# Card balancing implementation report

## Rules and tuning

The host merges `Config/card_base_config.json` with its existing custom overrides. The existing config transport carries categories, tags and the numeric `balance` dictionary. Change individual keys in the custom file. Existing card identifiers and stat enum ordinals are preserved.

A stat card spends `catchUp.ItemPoints`. Its price is points per unit, or points per percent if the stat uses fractional values. Explicit item parameters still take priority. CP is the point budget times `cpPerPoint`, currently 10 × 10 = 100. The `cp<Category>Min/Max` and `SynergyMin/Max` ratios define evaluation ranges. No CP limits apply in combat.

- Chest Armor and EnergyCore give 30, Life Armour gives 12.5% increased maximum Life, Swift Boots give 15% additive speed, Crit Dagger adds 12% crit chance (5% becomes 17%), Shaman Puppet gives 20 points and the seven typed orbs give 25%. Conversion prices are unchanged.
- The 14 new stat cards give 15% global damage, 50 points of critical damage, 12% less cooldown time, 35% area, 35% projectile speed, 30% ailment damage, 35% ailment duration, 8 points of lifesteal, 30% healing, regeneration and barrier effectiveness, 35% knockback, 25% projectile size and 30% self-buff duration.
- The 18 new mechanics are Living Fortress, Arcane Conductor, Explosive Hits, Critical Cascade, Thorns, Blood Magic, Shotgun, Endless Agony, Kinetic Impact, Movement Trails, One Punch, Execution Pyre, Hemomancer, Juggernaut, Unstable Power, Returning Projectiles, Ailment Spread and Plague Engine.
- Glass Cannon multiplies damage by 1.8 and Life by 0.6. Machine Gun multiplies direct damage by 0.5 and recharge time by 0.4. Immortal Flesh regenerates 1% max Life per second per copy and disables armor and energy shield. Blood Nova uses 12% of max Life on healing with a one-second interval. Explicit legacy Blood Nova power overrides retain healing-based scaling. Overflow is the existing overheal barrier.
- Copies add coefficients, projectile counts and flat bonuses. Trade-off factors compound by copy. Binary rules activate once. Endless Agony compounds the damage penalty for duplicate copies. Milestone amounts add to matching coefficients. Threshold checks read the permanent stat formula by default and do not write modifiers back into it. Set `temporaryMilestones` to 1 to count registered temporary sources. Each milestone has a value and a matching threshold key ending in `At`. Speed thresholds use absolute pixels per second against a base of 150.

Life Armour now uses `lifeIncreasePointsPerPercent` (0.8) or the fractional override `lifeIncrease` (0.125). Its old flat `statIncrease` override no longer applies. Living Titan adds 100% to the same pool and multiplies movement speed by 0.6 per copy. One of each gives 100 × (1 + 1 + 0.125) = 212.5 Life. A flat +8 round reward raises it to 108 × 2.125 = 229.5 Life.

StatBlock evaluates (base + flat) × (1 + sum of additive changes) × product of multiplicative factors. Area scales radius by the square root of the area multiplier. Critical chance uses points and ailment chance uses fractions. Each whole tier is guaranteed and the remainder is a probability. With default tier scaling the multiplier is 1 + tier × (1 + critical bonus). Crit milestones increase that bonus. Crit now applies before mitigation. Each matching defense reduces each packet by defense / (defense + 5 × damage). Recharge has a technical minimum and excess reduction shortens the shared cast delay.

### Reactions

On the host, equipped Chaos entries with behavior `reaction` subscribe to their On-prefixed tags. An existing item can be extended in JSON. A new item still needs an ID and registration. The following numeric parameters travel through the existing item configuration.

| Parameter | Meaning |
| --- | --- |
| basis | 0 event amount, 1 outgoing before defense, 2 packet sum after defense, 3 Life, 4 armor, 5 shield, 6 constant one |
| power, proc | Multiply the basis by both and by enabled copies |
| action | 0 area hit, 1 barrier, 2 advance cooldowns in seconds, 3 heal |
| element, radius, self | DamageType ordinal, area radius in pixels, center on owner if 1 |
| inherit | 1 skips outgoing damage modifiers and crit rerolls. Target mitigation remains independent |
| chance, direct | Probability in [0,1], require a direct hit if 1 |
| policy | 0 per event, 1 per target per root, 2 per root. A shared cast uses its cast root |
| interval, delay | Internal cooldown and scheduled delay in seconds |
| recursive | 0 suppresses the same family on a branch. 1 permits repetition within safety limits |

The shared queue tracks root budget, event and parent numbers, ancestry, original attacker and ability when available, item instance and proc coefficient. The shipped safety settings are 512 scheduled reactions per root, depth 8 and 1000 microseconds of queue processing per inventory per tick. Time slicing defers work. Budget exhaustion drops further descendants. The branch history reserves bit 63 for Wildfire. Extend the mask before adding a 64th Chaos family.

### Draft and previews

A successful pick blocks its GUID in the next two hands across rounds. Automatic passes advance the counter. Rerolls keep it unchanged. Set `balance.exhaustedPicks` to 1 to reproduce the older alternating-card combat fixtures.

The 44 entries in `catchUp.FlatBoons` include all positive build stats, typed bonuses and conversions. Negative conditions, capped aim speed and debug overrides for bounce and pierce counts stay out of the reward list. Cooldown uses a fractional multiplicative reduction. Other boons add in their stat's native units.

The host tracks accumulated time outside the safe area per player. Each tick deals base DPS × tick duration × (1 + `balance.zoneGrowthPerSecond` × prior exposure in seconds). The default 0.05 doubles DPS after 20 seconds outside. Returning to safety pauses exposure and the next round clears it.

Set `balance.categoryDraft` to 1 for the 2/1/1 distribution plus remaining unrestricted slots. Fully weighted draws remain the default. Slots count already reserved cards. Category draws reuse deck weights, eligibility and exhaustion. Existing escalating-draft grants remain separate. The editor-only host command `draft_rates` returns offers and successful picks per GUID for the current match, including rerolled offers.

Right-side icons below the kill feed group active milestones by stat. Hover for thresholds and effects. The inventory and player overview group items by ID and display counts, combined effects and per-copy descriptions. Ability tooltips separate the configured base from outgoing damage. Hold Shift to see flat contributions, conversions, typed bonuses, global scaling, hit modifiers and projectile factors. Conditional bonuses appear separately.

Previews evaluate replicated formulas and outgoing damage calculations without simulating combat or sampling RNG. Hover a stat for its thresholds or press C for the full character sheet. The estimates identify which scaling dimensions they include.

## Evaluation

Run `dotnet build CardBase.csproj` and then `python3 tools/playtest/builds_test.py` for the live scenarios. The editor-only `equip_build` command applies real inventory items to a controlled match. No personal deck is modified. For deterministic sensitivity estimates, run `python3 tools/playtest/balance.py`.

### Two-peer combat observations

Seed 39, a target with 500 Life and passive healing, one attack sequence per build. The attacker used Meteor unless otherwise specified. Values are samples after recovery time, rounded to one decimal. Queued actions include repeats. These scenarios use different attacks and investment levels and cannot establish comparative win rates.

| Build | Attacker max Life | Attacker remaining | Target remaining | Actions queued |
|---|---:|---:|---:|---:|
| Living Titan, Consecrated Slash | 125 | 125 | 474.0 | 0 |
| Glass Cannon | 60 | 60 | 449.5 | 1 |
| Vampire | 112.5 | 105.6 | 483.3 | 0 |
| Projectile Storm, Fireball | 100 | 100 | 482.8 | 13 |
| Plague Lord, Corrupted Bolt, Agony and Plagueburst | 100 | 100 | 479.1 | 0 |
| Speed Demon, movement only | 100 | 100 | 473.0 | 2 |
| Pure Stat Monster | 137.5 | 137.5 | 442.4 | 0 |
| Keystone Collector | 100 | 92 | 483.3 | 0 |

### Marginal estimates

The separate Python model compares a standardized 20-damage attack before and after each pick across the eight fixtures plus 80 seeded samples of 0, 3, 8 or 15 items. It reports the ratio minus one and counts unavailable ratios separately. Identical runs produced byte-identical output. It estimates steady damage, two-second cast burst, two targets, effective health, healing, mitigation, sustained survival, ailment damage, movement, casts, hits, procs and a time-to-kill race against fixed-cadence training bots.

| Card | Metric | Median | Mean | p95 |
|---|---|---:|---:|---:|
| Life Armour | Physical EHP | 12.5% | 12.1% | 12.5% |
| Chest Armor | Physical EHP | 30% | 28.6% | 30% |
| Global Damage | DPS | 15% | 14.6% | 15% |
| Crit Dagger | DPS | 11.4% | 12.9% | 21.1% |
| Crit Bonus | DPS | 2.4% | 3.5% | 8.7% |
| Explosive Hits | DPS | 29.2% | 25.2% | 30% |
| Living Fortress | DPS | 0% | 2.6% | 17.9% |

For an unarmored 100 Life character, 30 matching defense gives effective health of 220, 130, 112 and 106 against hits of 5, 20, 50 and 100. This applies to physical and poison hits for armor and to fire, ice and lightning for shield. Darkness, Holy and true damage bypass both.

### Performance

The four-peer `chaos_load_test.py` ran two 60-second windows. Baseline mean and p95 simulation tick times were 0.37 and 0.76 ms over 3,602 ticks. Stacked Fireballs, repeats, splits and reactions reached 6.08 and 8.86 ms over 3,607 ticks. Peak entities rose from 4 to 39. Both windows returned to zero entities. Aggregate relay traffic increased from 67.3 to 798.7 kB/s. These are local loopback measurements. Profile projectile replication on the target network before setting capacity targets.

### Follow-up and limits

- Keep the 15% global card for the next trial. Test an early-use benefit for Crit Bonus, which gives just 2.4% at base chance. Compare 25% and 30% Explosive Hits against actual clustered targets. Keep Living Fortress conditional until melee and armor pairings have enough samples.
- The Vampire sample spent 9 Life and recovered 2.08. Measure sustain with higher damage before changing cast cost. Compare healing and armor against frequent small hits separately from heavy hits.
- The estimates assume simultaneous projectile connections, full uptime and movement pulses connecting. They omit positional avoidance, actual ailment spread targets, return trajectories, cooldown contention, crowd control uptime and recursive branches. The live Speed Demon sequence illustrates the difference. Random model samples draw item names with replacement and do not replay deck legality. The race is a proxy for combat, not a measured PvP win rate.
- Build diversity, natural stat selection share and long-run balance require play data. No player preference data was collected. The 30–45% stat share is unverified.
- Existing specialized effects still have dedicated code. Configurable listeners operate on registered Chaos entries and aggregate copies per family. Root IDs are local to the host. A root can span multiple projectiles. Death and combat-end notifications have limited utility because pending combat work is discarded on death and round reset. Delayed callbacks and nonstandard ability paths do not all retain a cast root. Visual effects still use existing spawners and there is no separate new network batcher.
- Movement afterimages use delayed damaging pulses. Momentum boosts the first step on starts or reversals in the velocity-based controller. Knockback currently affects Escape Jump. Ailment duration modifiers apply to DoTs, and shield resistance covers Burn, Frost and Shock. High-chance spread follows eligible applications with an interval. Discharge uses shield stat rather than a separate energy store.
- Previews cover individual stat changes, selected derived effects, milestone crossings and approximate global/critical hit changes. They do not model every upgraded ability or chain. The old Item badge remains on item cards.

## Verification and file inventory

- `dotnet build CardBase.csproj` passed. The latest build reported zero warnings and zero errors.
- All existing ability, item and reward identifiers remain present. Swift Boots retains its 37-character legacy key. All 32 new IDs are valid UUIDs, registered once, with existing icon files.
- `stack_display_test.py` checks grouped inventory totals, milestone icons, speed, Grappling Hook travel on both peers, equal projectile sizes, 44 boon choices and flat round rewards scaling with Life bonuses. The damage check starts with 20 Fire, adds Fire Orb, two Glass Cannons, Global Damage, Machine Gun, Multishot and One Punch, and verifies a displayed 87.33 Fire with the original 20 preserved.
- Rendered client checks confirmed the C screen, stat hover placement, Titan sprite size and moving Grappling Hook tether. Arena tests compare successive damage ticks. The three-player reward test verifies that a two-type deck passes on the third hand and offers the first type on the fourth.
- The six checks in `scaling_test.py` passed on two peers. They cover one application of inherited damage and offer counts, 200% crit including milestone bonuses, category composition, a bounded heal/overheal/damage loop, cast Life cost with lifesteal, and milestone removal/reactivation.
- All eight fixtures in `builds_test.py` passed. The smoke, combo, round rewards, Chaos, Chaos defense, geometry, projectile, reactions and repeat suites passed during development. Exact damage fixtures turn off milestone regeneration to isolate damage packets. A rendered second draft showed the four available offers and unobstructed controls. The load test and deterministic model are described above.
- Full PvP balance, long-running online sessions and platform exports have not been verified.

### Added files

- `Scripts/Components/Inventory/BuildEffects.cs`, `Scripts/Items/ScalingItem.cs`, `Scripts/PlayerScripts/Milestone.cs`, `Scripts/PlayerScripts/StatDisplay.cs`
- `tools/playtest/balance.py`, `tools/playtest/builds_test.py`, `tools/playtest/scaling_test.py`, `tools/playtest/stack_display_test.py`
- `docs/card-balancing.md`

### Modified files by directory

- `project.godot`, `Scenes/Projectiles/GrapplingProjectile.tscn`, `Scenes/stat_overview_element.tscn`
- `Scripts/Abilities/Definitions/Range/GrapplingHookAbility.cs`, `Scripts/Abilities/Projectiles/Types/GrapplingHook.cs`
- `Scripts/Components/Visual/VisualComponent.cs`, `Scripts/GameSettings/RoundRewards.cs`, `Scripts/Scenes/Game/BattleRoyaleArea.cs`, `Scripts/Scenes/Game/Tooltip.cs`
- `tools/playtest/arena_test.py`, `tools/playtest/combo_test.py`, `tools/playtest/chaos_load_test.py`, `docs/architecture.md`, `docs/player-guide.md`
- `Config/` — `card_base_config.json`
- `Scripts/Abilities/Buffs/Ailments/` — `Frost.cs`, `ShockDebuff.cs`
- `Scripts/Abilities/Buffs/` — `BaseDoTBuff.cs`, `Buff.cs`, `FastMovement.cs`, `SnowballSlow.cs`
- `Scripts/Abilities/Core/` — `Ability.cs`
- `Scripts/Abilities/Damage/` — `DamageCalculator.cs`
- `Scripts/Abilities/HitMods/` — `IHitModifier.cs`
- `Scripts/Abilities/Projectiles/Core/` — `ProjectileSpawnRequest.cs`
- `Scripts/Abilities/Runtime/Areas/` — `AbilityVolume.cs`
- `Scripts/Abilities/Runtime/Combat/` — `HitResolver.cs`
- `Scripts/Abilities/Runtime/Spawning/` — `GlobalAbilitySpawner.cs`
- `Scripts/Cards/` — `CardDamagePart.cs`, `CardPresentation.cs`
- `Scripts/Components/Combat/` — `AbilityComponent.cs`, `HealthComponent.cs`
- `Scripts/Components/Inventory/` — `ChaosCombat.cs`, `ChaosShots.cs`, `ItemManagerComponent.cs`
- `Scripts/Components/Movement/` — `MoveComponent.cs`
- `Scripts/Components/Stats/` — `StatblockComponent.cs`
- `Scripts/GameSettings/` — `CardSystem.cs`, `GameFlowController.cs`, `GameplayConfigManager.cs`
- `Scripts/Items/` — `LifeArmour.cs`, `CombatItem.cs`, `Chaos.cs`, `ItemManager.cs`
- `Scripts/PlayerScripts/` — `PlayerCharacter.cs`, `StatCore.cs`
- `Scripts/Scenes/Game/` — `Hud.cs`, `InventoryItemSlot.cs`, `OverviewPlayer.cs`, `RewardSlot.cs`, `PlayerUi.cs`, `StatOverviewElement.cs`
- `addons/cardbash_playtest/` — `PlaytestBridge.cs`
- `docs/` — `implementation-status.md`
- `tools/playtest/` — `chaos_defense_test.py`, `chaos_geometry_test.py`, `chaos_projectile_test.py`, `chaos_reactions_test.py`, `chaos_repeat_test.py`, `chaos_test.py`, `round_rewards_test.py`, `server.py`, `smoke_test.py`
