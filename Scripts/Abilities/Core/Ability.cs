using System.Collections.Generic;
using CardBase.Scripts.Abilities.TriggerStrategy;
using CardBase.Scripts.Items;
using System.Linq;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Abilities;

public enum AbilityState
{
    Ready,
    Active,
    OnCooldown,
}

public abstract class Ability : BaseCardableObject
{
    /**
     * @brief Base cooldown
     */
    public double BaseCooldown { get; set; }

    /**
     * @brief Current cooldown. Is set to the @ref BaseCooldown.
     */
    public double CurrentCooldown { get; set; }

    /**
     * @brief Base damage of the ability.
     */
    public double BaseDamage { get; set; }

    internal float ProjectileDamage => this switch
    {
        CorruptedBolt => Buffs.DoTs.Corruption.TotalDamage,
        Agony => Buffs.DoTs.Agony.TotalDamage * (UpdateCounter >= 1 ? 4 : 1),
        _ => (float)BaseDamage
    };

    public DamageType BaseType { get; set; }

    /**
     * @brief Maximum stacks. Has to be at least one.
     */
    public int MaxStack { get; set; }

    /**
     * @brief Current stack count. If count == 0 ability is disabled.
     */
    public int CurrentStack { get; set; }

    /**
     * @brief Internal update counter. tracks the current state.
     */
    public int UpdateCounter { get; protected set; }

    /**
     * @brief Strategy how the ability is triggered. Can be changed.
     */
    protected ITriggerStrategy TriggerStrategy { get; set; }

    /**
     * @brief The caller of the ability.
     */
    protected IEntityComponent Caller;

    /**
     * @brief  The on hit modifier assigned to the ability.
     */
    protected List<IHitModifier> _hitModifiers = new List<IHitModifier>();

    /**
     * @brief The base alignment chance of the ability. 
     */
    protected float BaseAilmentChance;


    protected float ChargeAmount;

    public float ChargeTime { get; protected set; }

    protected float ChargePower;

    private bool activated;
    internal bool HasTag(string tag) => definition?.Tags?.Contains(tag) == true ||
        definition?.Behavior == "fireball" && tag == "DamagingProjectile";
    internal float ReleaseCharge { get; private set; }
    internal float HeldCharge { get; private set; }
    internal uint Cancellation { get; private set; }
    private bool charging;
    private float chargeSeconds;
    internal bool HasPendingUse => activated || charging;
    private bool useSucceeded = true;

    protected bool AutoCast = false;

    protected virtual bool UsesStandardCooldown => true;

    private AbilityKeyState lastInputState = AbilityKeyState.ABILITY_NONE;

    protected GlobalAbilitySpawner GlobalAbilitySpawner { get; }
    private readonly GameplayConfigEntry definition;

    protected Ability(string guid, IEntityComponent creator) : base(guid)
    {
        TriggerStrategy = new SimpleTriggerStrategy();
        MaxStack = 1;
        BaseCooldown = 1.0;
        Caller = creator;
        definition = GameplayConfigManager.GetEntry(GameplayConfigKind.Ability, guid);
        ApplyGameplayConfig(definition);
        GlobalAbilitySpawner = (creator as PlayerCharacter)?.Match.AbilitySpawner;
    }

    public virtual List<IHitModifier> GetHitModifiers()
    {
        return _hitModifiers;
    }

    public virtual void ProcessAbility(float delta)
    {

    }

    public virtual void ClearAbility()
    {

    }

    public virtual void PrepareForCardDraw()
    {
        CurrentStack = 0;
        CurrentCooldown = GetCooldownDuration();
    }

    public virtual void BeginCombat()
    {

    }

    public abstract void RoundReset();

    /**
     * @brief Updates the cooldown of the ability. Updates the stack count.
     */
    public void UpdateCooldown(double delta)
    {
        ProcessPassive(delta);
        if (!UsesStandardCooldown)
        {
            return;
        }

        if (AutoCast)
        {
            if (!preventAutoCast())
            {
                if (CurrentCooldown > 0)
                {
                    CurrentCooldown -= delta;
                }
                else
                {
                    CurrentStack++;
                    Activate();
                    Use();
                    CurrentCooldown = GetCooldownDuration();
                }
            }
        }
        else
        {
            if (CurrentStack == MaxStack)
            {
                return;
            }

            CurrentCooldown -= delta;
            while (CurrentCooldown <= 0 && CurrentStack < MaxStack)
            {
                CurrentStack++;
                if (Caller is PlayerCharacter owner) owner.ItemManagerComponent.Emit("OnCooldownCompleted", amount: 1);
                CurrentCooldown += System.Math.Max(.000001, GetCooldownDuration());
                if (CurrentStack == MaxStack) CurrentCooldown = GetCooldownDuration();
            }
        }
    }

    protected virtual void ProcessPassive(double delta)
    {
    }

    protected virtual bool preventAutoCast()
    {
        return false;
    }

    internal double BaseRechargeDuration => BaseCooldown * (Caller != null
        && Caller.TryGetComponent(out ItemManagerComponent items) ? items.GetRewardRechargeMultiplier(GUID) *
            (HasTag("DamagingProjectile") ? Mathf.Pow(Chaos.HighCaliber.Param("recharge", 1.3f), items.Count(Chaos.HighCaliber)) : 1) : 1);

    internal double DurationNow => GetCooldownDuration();
    internal static double MinimumCooldown => System.Math.Max(.000001, GameplayConfigManager.Tune("minimumCooldown", .001f));
    internal double RawCooldown => Caller != null && Caller.TryGetComponent(out StatblockComponent stats)
        ? BaseRechargeDuration * stats.GetStat(StatType.CooldownReduction) * ((Caller as PlayerCharacter)?.ItemManagerComponent.Recharge ?? 1)
        : BaseRechargeDuration;

    protected double GetCooldownDuration()
    {
        return System.Math.Max(MinimumCooldown, RawCooldown);
    }

    public virtual bool Activate()
    {
        if (CurrentStack == 0)
        {
            return false;
        }

        CurrentStack--;
        this.activated = true;

        return true;
    }

    protected bool ActivateWithoutStack()
    {
        this.activated = true;
        return true;
    }

    public void Charge(double delta)
    {
        if (!activated)
        {
            ChargeAmount = 0;
            return;
        }

        if (ChargeAmount < 1)
        {
            ChargeAmount += (float)delta / ChargeTime;
        }
    }

    public void Use()
    {
        ChargeAmount = 0;
        if (this.activated)
        {
            useSucceeded = true;
            var previousCast = GlobalAbilitySpawner?.CurrentCastEffects;
            if (GlobalAbilitySpawner != null) GlobalAbilitySpawner.CurrentCastEffects = new AbilityCastEffects { Path = new Branch(new ActionBudget { Origin = DisplayName }) };
            try
            {
                InternalUse();
                if (useSucceeded && Caller is PlayerCharacter player)
                {
#if TOOLS
                    player.ItemManagerComponent.RecordCast(GlobalAbilitySpawner.CurrentCastEffects.Path);
                    CardBase.Playtesting.PlaytestBridge.RecordUse(player, GUID, GlobalAbilitySpawner.CurrentCastEffects.Path);
#endif
                    player.ItemManagerComponent.Emit("OnCast", GlobalAbilitySpawner?.CurrentCastEffects?.Path, amount: 1);
                }
            }
            finally
            {
                if (GlobalAbilitySpawner != null) GlobalAbilitySpawner.CurrentCastEffects = previousCast;
            }
            this.activated = false;
            if (useSucceeded && Caller.TryGetComponent(out AbilityComponent ac))
            {
                if (Caller is PlayerCharacter caster && caster.Multiplayer.IsServer())
                    caster.ItemManagerComponent.PayLife(DisplayName);
                ac.NotifyAbilityCasted(this);
            }
        }
    }

    protected void MarkUseFailed()
    {
        useSucceeded = false;
    }

    public virtual void InternalUse()
    {

    }

    private void ApplyGameplayConfig(GameplayConfigEntry config)
    {
        if (config == null)
        {
            return;
        }

        if (!string.IsNullOrWhiteSpace(config.DisplayName)) DisplayName = config.DisplayName;
        if (!string.IsNullOrWhiteSpace(config.Description)) Description = config.Description;
        if (!string.IsNullOrWhiteSpace(config.IconPath)) IconPath = config.IconPath;
        if (config.Cooldown.HasValue) BaseCooldown = config.Cooldown.Value;
        if (config.BaseDamage.HasValue) BaseDamage = config.BaseDamage.Value;
        if (config.MaxStack.HasValue) MaxStack = System.Math.Max(1, config.MaxStack.Value);
        if (config.BaseAilmentChance.HasValue) BaseAilmentChance = (float)config.BaseAilmentChance.Value;
        if (config.DamageType.HasValue
            && System.Enum.IsDefined(typeof(DamageType), config.DamageType.Value))
        {
            BaseType = (DamageType)config.DamageType.Value;
        }
    }

    protected float ConfigParam(string paramName, float fallback)
    {
        return definition?.GetParam(paramName, fallback) ?? fallback;
    }

    protected int ConfigParam(string paramName, int fallback)
    {
        return Mathf.RoundToInt(ConfigParam(paramName, (float)fallback));
    }

    protected void ApplyProjectileConfig(ProjectileSpawnRequest request)
    {
        if (request == null)
        {
            return;
        }

        request.Movement.Speed = ConfigParam("projectileSpeed", request.Movement.Speed);
        var movementMode = ConfigParam("movementMode", (int)request.Movement.Mode);
        if (System.Enum.IsDefined(typeof(MovementMode), movementMode))
        {
            request.Movement.Mode = (MovementMode)movementMode;
        }

        request.Movement.BounceCount = ConfigParam("bounceCount", request.Movement.BounceCount);
        if (Caller != null && Caller.TryGetComponent(out StatblockComponent statblock))
        {
            var bounceOverride = Mathf.RoundToInt(statblock.GetStat(StatType.ProjectileBounceCount));
            if (bounceOverride >= 0)
            {
                request.Movement.BounceCount = bounceOverride;
            }
        }

        request.Movement.AngleOffset = ConfigParam("angleOffset", request.Movement.AngleOffset);
        request.Collision.PierceCount = ConfigParam("pierceCount", request.Collision.PierceCount);
        if (Caller != null && Caller.TryGetComponent(out StatblockComponent pierceStatblock))
        {
            var pierceOverride = Mathf.RoundToInt(pierceStatblock.GetStat(StatType.ProjectilePierceCount));
            if (pierceOverride >= 0)
            {
                request.Collision.PierceCount = pierceOverride;
            }
        }

        request.Collision.CollisionMask = (uint)ConfigParam("collisionMask", (int)request.Collision.CollisionMask);
        request.Reach = ConfigParam("projectileReach", request.Reach);
        request.Pull.Radius = ConfigParam("pullRadius", request.Pull.Radius);
        request.Pull.Strength = ConfigParam("pullStrength", request.Pull.Strength);
        request.Health.Life = ConfigParam("projectileHealth", request.Health.Life);

        var uniformScale = ConfigParam("projectileScale", request.Visual.Scale.X);
        request.Visual.Scale = new Vector2(
            ConfigParam("projectileScaleX", uniformScale),
            ConfigParam("projectileScaleY", uniformScale));
        request.Visual.AnimationOffset = new Vector2(
            ConfigParam("animationOffsetX", request.Visual.AnimationOffset.X),
            ConfigParam("animationOffsetY", request.Visual.AnimationOffset.Y));
    }

    protected void ApplyVolumeConfig(AbilityVolumeStats stats, bool applyAngleOffset = true)
    {
        if (stats == null)
        {
            return;
        }

        stats.Radius = ConfigParam("radius", stats.Radius);
        stats.Angle = ConfigParam("angle", stats.Angle);
        if (applyAngleOffset)
        {
            stats.AngleOffset = ConfigParam("angleOffset", stats.AngleOffset);
        }
        stats.ActivationTime = ConfigParam("activationTime", stats.ActivationTime);
        stats.Duration = ConfigParam("duration", stats.Duration);
        stats.TickInterval = ConfigParam("tickInterval", stats.TickInterval);
        stats.ShapeUpdateInterval = ConfigParam("shapeUpdateInterval", stats.ShapeUpdateInterval);
        ApplyVolumeDamagePreview(stats);
    }

    protected bool DealAbilityHit(IEntityComponent target, AbilityVolume volume, float damage, string effectName = null)
    {
        if (!target.TryGetComponent(out DamageAbleComponent receiver)) return false;
        return receiver.ReceiveHit(new Hit(volume, new HitContext
        {
            AbilityGuid = GUID,
            Source = Caller,
            Target = target,
            EffectName = effectName,
            Damages = new() { [BaseType] = new Damage
                { Type = BaseType, DamageNumber = damage, AilmentChance = BaseAilmentChance } },
        }));
    }

    internal static float StrikeRange(float charge) => 1 + charge * Chaos.PowerAttack.Param("range", .5f);

    protected void SpawnMeleeStrike(AbilityVolumeStats stats)
    {
        if (Caller is not PlayerCharacter player) return;
        stats.Radius *= StrikeRange(ReleaseCharge);
        var multiplier = 1 + ReleaseCharge * Chaos.PowerAttack.Power();
        var strike = GlobalAbilitySpawner.SpawnAbilityVolume(stats);
        if (strike != null)
        {
            strike.IsMeleeStrike = true;
            strike.StrikeAbility = this;
            strike.StrikeCancellation = Cancellation;
            strike.StrikePower = multiplier;
            strike.ProcessPhysicsPriority = -1;
            player.ItemManagerComponent.Repeat(stats, strike, true);
        }
    }

    protected void ApplyVolumeDamagePreview(AbilityVolumeStats stats)
    {
        if (stats == null)
        {
            return;
        }

        stats.BaseDamageType = BaseType;
        IEnumerable<DamageModifier> damageModifiers = System.Array.Empty<DamageModifier>();
        if (Caller != null && Caller.TryGetComponent(out StatblockComponent statblock))
        {
            damageModifiers = statblock.GetDamageModifiers();
        }

        stats.DamageTypePercentages = DamageCalculator.PreviewDamageTypeMix(BaseType, damageModifiers);
    }

    public void HandleInput(AbilityKeyState state, double delta)
    {
        if (state == AbilityKeyState.ABILITY_PRESSED && !charging && Caller is PlayerCharacter owner)
        {
            var card = HasTag("Strike") ? Chaos.PowerAttack : Chaos.Railgun;
            if (owner.ItemManagerComponent.Bound(card, GUID))
            {
                charging = CurrentStack > 0;
                HeldCharge = 0;
                chargeSeconds = Mathf.Max(.001f, card.Param("seconds", 1));
                return;
            }
        }
        if (charging)
        {
            if (state == AbilityKeyState.ABILITY_RELEASED)
            {
                charging = false;
                ReleaseCharge = HeldCharge;
                HeldCharge = 0;
                if (Activate()) Use();
                ReleaseCharge = 0;
            }
            else HeldCharge = Mathf.Min(1, HeldCharge + (float)delta / chargeSeconds);
            return;
        }
        switch (state)
        {
            case AbilityKeyState.ABILITY_PRESSED:
                if (lastInputState is AbilityKeyState.ABILITY_PRESSED or AbilityKeyState.ABILITY_HOLD)
                {
                    TriggerStrategy.OnKeyPressed(this, delta);
                }
                else
                {
                    TriggerStrategy.OnKeyJustPressed(this);
                }
                break;
            case AbilityKeyState.ABILITY_HOLD:
                TriggerStrategy.OnKeyPressed(this, delta);
                break;
            case AbilityKeyState.ABILITY_RELEASED:
                TriggerStrategy.OnKeyReleased(this);
                break;
            default:
                break;
        }

        lastInputState = state;
    }

    public bool CanUpgrade => UpdateCounter < 2;

    public void ApplyUpdate()
    {
        switch (UpdateCounter)
        {
            case 0:
                ApplyUpdate1();
                break;
            case 1:
                ApplyUpdate2();
                break;
            default:
                return;
        }
        UpdateCounter++;
    }

    protected abstract void ApplyUpdate1();
    protected abstract void ApplyUpdate2();

    public void CancelAbility()
    {
        this.activated = false;
        Cancellation++;
        charging = false;
        HeldCharge = 0;
        this.InternalCancel();
    }

    protected virtual void InternalCancel()
    {

    }
}
