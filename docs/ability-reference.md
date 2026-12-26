# Cardbash ability reference

All 24 built-in abilities and their default balance values. Tier I is the starting card. The first and second upgrades are Tiers II and III, and their effects are cumulative. Recharge times are per charge. Damage and ailment chances are listed before player stats, items, and target defenses.

[Projectiles](#projectiles) · [Melee](#melee) · [Area and channeled abilities](#area-and-channeled-abilities) · [Utility](#utility) · [Shared scaling and ailments](#shared-scaling-and-ailments)

## Projectiles

### Fireball

- **Base.** Fires a projectile for **16 Fire** damage with 0% base Burn chance. **1.5 s** recharge, **1** charge. Speed **360 px/s**, reach **1440 px**.
- **Tier II.** Capacity rises to **2 charges**.
- **Tier III.** A hit on a surviving target places a delayed blast at the target's position. It deals **50 Fire** after **3 s** in a **50 px** base radius. The blast has 0% base Burn chance.
- **Scaling.** The blast scales separately with Fire damage modifiers and conversion. Its radius is `50 × (1 + increased AoE range)`.

### Ice Arrow

- **Base.** Deals **25 Ice** with a **35%** Frost chance per hit. **5 s** recharge, **1** charge. Speed **750 px/s**, reach **2250 px**, **1** wall bounce. Pierces **1** target and can hit **2** in total by default.
- **Tier II.** Adds **1** pierce for up to **3** total targets with default stats.
- **Tier III.** Every successful hit after the first applies **1 guaranteed extra Frost stack** alongside the normal roll.
- **Scaling.** The extra pierce is added after any player pierce override. A blocked hit stops the arrow.

### Grappling Hook

- **Base.** Fires a hook and roots the caster until the projectile is destroyed. A hooked target is moved to the caster's position after **1 s**. The hook deals no damage.
- **Attributes.** **9 s** recharge, **1** charge. Speed **650 px/s**, reach **780 px**.
- **Tiers II and III.** No additional effects are implemented.

### Corrupted Bolt

- **Base.** Applies Corruption on contact for **30 Darkness over 10 s**, ticking for **1.5** every **0.5 s**. A repeat application from the same caster while it is active neither adds a stack nor refreshes it. No direct impact damage.
- **Attributes.** **6 s** recharge, **1** charge. Speed **750 px/s**, reach **3000 px**.
- **Tier II.** Delivers the first **1.5 damage** tick on contact and uses **0.5 s** of the DoT duration. The damage budget stays at **30**.
- **Tier III.** If a target dies with Corruption active, the remaining DoT transfers to the nearest eligible enemy within **180 px** who lacks the caster's Corruption. Each application can transfer once.

### Agony

- **Base.** Applies **1 Agony stack** on contact. Each active stack deals **10 Darkness over 15 s**, with a tick every **0.5 s**. Reapplication refreshes the duration and adds stacks up to **11 per caster**. No direct impact damage.
- **Attributes.** **5 s** recharge, **1** charge. Speed **750 px/s**, reach **3000 px**.
- **Tier II.** Applies **4 stacks** per hit, subject to the stack cap.
- **Tier III.** Contact also starts a **260 px** area around the caster. After **1 s**, eligible targets in the area receive the same **4 stacks**.

### Orbiting Ice Shard

- **Base.** Passively grows one shard every **3.5 s**, up to **3** in a **100 px** orbit. Each shard is spent on contact and deals **14 Ice** with a **25%** Frost chance.
- **Freeze combo.** A successful hit checks for **6 or more Frost stacks** after the hit's Frost roll. It consumes Frost and stuns the target for **1 s**.
- **Tier II.** Raises the base Frost chance to **30%**.
- **Tier III.** Activating the ability launches all stored shards toward the aim point at **750 px/s**, each with a reach of **3000 px**. The shards retain their hit and Freeze effects.

### Ric-O-Spam

- **Base.** Fires a ricocheting projectile for **20 Physical** damage. Wall impacts can spawn a new shot with the parent's remaining reach. A returning shot that hits its caster deals **5 Physical** self-damage.
- **Attributes.** **4.5 s** recharge, **1** charge, **750 px/s** starting speed, **4500 px** reach, and **2** wall bounces per projectile. Spread is roughly **±15°**. Up to **2** cast groups stay active. With the default split threshold of **8**, the spawn check allows up to **9** live projectiles per group.
- **Tier II.** Capacity rises to **2 charges**.
- **Tier III.** Clone speed scales by **1.2× per generation** and reaches the **3×** cap at generation **6**. Damage per projectile stays at the base amount.

### Snowball

- **Base.** Rolls a growing projectile that applies a **10 s** movement slow on contact. The slow scales with the ball's horizontal size to a **50%** cap. It starts at about **5.3%** at scale **1**.
- **Attributes.** **6 s** recharge, **1** charge. Speed **500 px/s**, reach **4000 px**, starting health **20**, and growth of **0.6×** its starting scale per second. The hit callback applies the slow only. The configured **1 Ice** damage and health growth currently have no gameplay effect.
- **Tier II.** Increases size growth by **20%**, to **0.72×** starting scale per second.
- **Tier III.** No additional effect is implemented.

## Melee

### Flicker

- **Base.** Aim within **64 px** of an enemy up to **360 px** away. Blink **52 px** behind them and slash toward them for **18 Physical** after **0.14 s**. You can turn throughout the **0.55 s** root. An empty target or blocked landing preserves the charge. **5 s** recharge.
- **Tier II.** Landing the slash on an enemy immediately restores the charge.
- **Tier III.** You can move at **50% speed** during recovery.

### Soul Harvest

- **Base.** A **120°** sweep hits enemies within **145 px** for **16 Darkness** after **0.2 s**. Each enemy hit drops a fragment within **60 px** of their position. It lasts **8 s**. Walk over your fragment to heal **4 life** and gain a soul stack for the round. **3 s** recharge.
- **Tier II.** Each collected soul adds **3 Darkness** to subsequent sweeps.
- **Tier III.** Every third fragment releases an **18 Darkness** pulse within **150 px** of the pickup. You keep the stacks.

### Fire Slash

- **Base.** Sweeps a **120°** arc for **30 Fire** damage. **2 s** recharge, **1** charge, **200 px** radius, **0.125 s** wind-up. Base Burn chance is **0%**.
- **Tier II.** Raises the base Burn chance to **35%**.
- **Tier III.** Each target caught in a sweep schedules another sweep around the caster. Follow-ups can trigger further sweeps. The default arc, radius, and wind-up stay at **120°**, **200 px**, and **0.125 s** because the shared volume config also applies to follow-ups.

### Lightning Strike

- **Base.** Strikes a narrow arc for **38 Lightning** damage with **0%** base Shock chance. **6 s** recharge, **1** charge, **300 px** radius, **20°** arc, **0.125 s** wind-up.
- **Tier II.** Reduces remaining recharge to **0.1 s** when its hit leaves a target alive.
- **Tier III.** Each landed primary hit can chain to **1** nearby eligible target within **180 px**. A chained hit deals **50%** of base damage (**19 Lightning**). Targets already hit by the primary arc or another chain from the cast are skipped.

### Consecrated Slash

- **Base.** Strikes in four directions spaced **90°** apart. Deals **28 Holy** once per target per cast. **2 s** recharge, **1** charge, **200 px** radius, **45°** per arc, **0.4 s** wind-up.
- **Tier II.** Adds **20°** to each arc, for **65°** by default. The implementation caps each arc at **90°**.
- **Tier III.** The first successful enemy hit in each cast grants the caster and teammates within **180 px** a shield that absorbs up to **10 damage** over **3 s**. A new shield from the same caster replaces the remaining absorption and refreshes the duration.

### Poison Jab

- **Base.** Jabs for **20 Poison** with a **60%** Poison chance. **3 s** recharge, **1** charge, **200 px** radius, **120°** arc, **0.2 s** wind-up.
- **Tier II.** A hit against an already Poisoned target applies Toxic Wound. It increases incoming Poison damage by **25%** for **4 s**, including Poison ticks. The triggering jab checks for existing Poison before its own ailment roll.
- **Tier III.** Lunges toward the aim direction before the jab using **650** movement strength for **0.15 s**.

### Dark Edge

- **Base.** Consumes active Darkness-type stacks on each hit target, including Darkness, Agony, and Corruption. Damage is **8 Darkness per stack** when stacks are consumed, or **8 Darkness** against a target without stacks.
- **Attributes.** **4 s** recharge, **1** charge, **200 px** radius, **160°** arc, **0.225 s** wind-up. Base Darkness ailment chance is **0%**.
- **Tier II.** Refunds **0.25 s** of recharge per stack consumed, up to **1.5 s per cast**, with a **0.05 s** recharge floor.
- **Tier III.** Consuming **4 or more** stacks from a target triggers a pulse at that target's position after **0.15 s**. The pulse applies **1 Darkness stack** for **2 s** in a **140 px** radius.

### Shatter Strike

- **Base.** Hits for **25 Ice** with a **25%** Frost chance. It consumes existing Frost on the target and adds **10% of base damage per stack**. For example, four stacks make the hit **35 Ice** before other modifiers.
- **Attributes.** **5 s** recharge, **1** charge, **250 px** radius, **45°** arc, **0.25 s** wind-up.
- **Tier II.** Consuming Frost sends splinters after **0.12 s**, applying **1 Frost stack** to other eligible enemies within **130 px** of the primary target.
- **Tier III.** Consuming at least **4 Frost stacks** roots the primary target for **0.75 s**.

### Plagueburst

- **Base.** Deals **8 Darkness** plus **8 for each consumed Agony or Corruption stack**. **8 s** recharge, **1** charge, **220 px** radius, **90°** arc, **1 s** wind-up. The hit uses a **10%** Darkness ailment chance in code.
- **Tier II.** Spreads the consumed debuff types to other eligible targets within **90 px** after **0.05 s**. It applies **1** new Corruption and up to **2** Agony stacks, according to what was consumed.
- **Tier III.** Consuming both types doubles the entire hit. With **1 Agony and 1 Corruption**, the current formula is **(8 + 16) × 2 = 48 Darkness** before other modifiers.

## Area and channeled abilities

### Charging Beam

- **Base.** Hold to channel a **400 × 32 px** beam for up to **3 s**. **8 s** recharge starts when the channel ends. **1** charge. Movement and aim rotation each receive a **50%** penalty while channeling.
- **Damage and Shock.** Base rate is **4 Lightning/s** or **2 per 0.5 s tick**. Damage uses the target's existing Shock count before the hit applies another stack. At Tiers I and II the multiplier is the count clamped to **1–5×**. The beam applies Shock directly on landed ticks. Its own Shock refreshes to **0.75 s** and reduces Energy Shield by **5% per stack**, capped at an **80%** reduction.
- **Tier II.** Reaching each new **5-stack** milestone creates a **16 Lightning** burst in a **100 px** radius after **0.5 s**. Hits at the existing cap refresh Shock without creating another burst.
- **Tier III.** Raises the cap to **100** and the beam's Shock duration to **12 s**. Above five stacks, each additional stack adds **10% of base beam damage**. The multiplier is **6.5× at 20** and **14.5× at 100**, with bursts continuing at each new multiple of five.

### Meteor

- **Base.** Spends all available charges at once. Each charge creates one impact for **20 Fire** with a **10%** Burn chance. One impact lands at the aim point and the others are spaced around it at a **115 px** offset. Direct impacts can overlap and each deal damage.
- **Attributes.** **8 s** recharge, **3** charges, **600 px** aim range, **70 px** impact radius, **1 s** wind-up.
- **Tier II.** Capacity rises to **5 charges**.
- **Tier III.** Each impact leaves Scorched Ground for **2.5 s**, dealing **8 Fire/s** in **0.5 s** ticks without rolling Burn. Overlapping patches from the same caster share a damage cadence per target.

### IceStorm

- **Base.** Places a storm up to **400 px** away. The **300 px** radius area starts after **1 s**, lasts **5 s**, and deals **10 Ice/s** or **5 per 0.5 s tick**. **10 s** recharge, **1** charge. The code uses **10%** base Frost chance per tick.
- **Tier II.** Raises the base Frost chance to **50%** per tick.
- **Tier III.** A successful tick checks for **6 or more Frost stacks** after its own Frost roll, consumes them, and stuns the target for **3 s**.

## Utility

### Blink

- **Base.** Teleports toward the aim point up to **325 px** away with no default cast delay. **7 s** recharge, **1** charge.
- **Tier II.** Leaves a targetable afterimage at the departure point for **1.5 s**, with **20** base life and a **12 px** collision radius. Life scales as `max(1, 20 × (1 + increased minion life))`.
- **Tier III.** No additional effect is implemented.

### Escape Jump

- **Base.** Leaps backward from the aim direction using **850** knockback strength for **0.6 s**. **8 s** recharge, **1** charge.
- **Tier II.** Leaves smoke at the departure point. After **0.05 s**, it slows affected targets by **30%** while they remain in the **120 px** radius. Smoke lasts **2.5 s**.
- **Tier III.** CounterLeap adds **20 percentage points** to each damage-type bonus for **10 s**. The current buff lasts for the full duration even after a hit.

### Stealth walk

- **Base.** Hides the caster for **4.5 s**. Taking damage or casting another ability ends stealth at Tier I. **15 s** recharge, **1** charge.
- **Tier II.** Grants **20%** movement speed for up to **4.5 s**. Breaking stealth also ends the speed buff.
- **Tier III.** Taking damage no longer reveals the caster. Casting another ability still ends stealth and the speed buff.

### Aegis

- **Base.** Passively grows up to **2** shields, one every **12 s**. Recharge pauses while an eligible target is in the **50 px** detection ring. Each shield blocks one projectile hit.
- **Tier II.** Blocking grants Impact Surge, adding **10 percentage points** to each damage-type bonus for **3 s**. Further blocks refresh it.
- **Tier III.** Shared Guard can spend the caster's stored shields to block projectiles for teammates within **110 px**. The teammate's own interceptors take priority. A shared block can trigger Impact Surge.

## Shared scaling and ailments

- **Damage.** Ability formulas provide the starting damage. The regular hit pipeline applies conversion, extra damage, typed damage modifiers, target mitigation, then critical hits. Armor mitigates Physical and Poison. Energy Shield mitigates Fire, Ice, and Lightning. Holy and Darkness bypass those defenses. Players start with **5%** critical chance and a **2×** critical multiplier before Critical Bonus.
- **Recharge.** Effective recharge is the configured cooldown multiplied by applicable reward and player cooldown multipliers. Manual abilities also start a separate **0.4 s** shared cooldown, reduced by Ability Delay Reduction.
- **Projectile stats.** Player bounce and pierce overrides replace the relevant base request values when supplied. Pull Radius and Pull Strength add to projectile pull settings. Ice Arrow applies its Tier II pierce bonus after the override.
- **Ailment rolls.** Global Ailment Chance adds percentage points to the configured chance where the hit rolls an ailment, up to **100%**. Guaranteed effects such as the beam's Shock and Agony's stacks use their own application rules.
- **Burn and Poison.** Burn deals **10 Fire over 10 s**. Poison deals **2 Poison/s per active stack** for **5 s**. Both use **0.5 s** ticks.
- **Frost.** Lasts **10 s** and refreshes on application. The slow per caster is **20% + 4 percentage points per stack**, starting at **24%** for one stack. The current runtime permits up to **6 stacks per caster**. Frost-consuming combos count across casters.
- **Darkness.** The standard Darkness ailment reduces vision and lasts **5 s**. Dark Edge counts active Darkness-type buffs, while Plagueburst specifically counts Agony and Corruption.

The default balance file also contains projectile presentation, collision, and area timing parameters. A game's host can supply overrides via `user://card_custom_config.json`. [Default ability config](../Config/card_base_config.json) · [Ability implementations](../Scripts/Abilities/Definitions) · [Combo formulas](../Scripts/Abilities/Runtime/Combat/CombatCombos.cs)
