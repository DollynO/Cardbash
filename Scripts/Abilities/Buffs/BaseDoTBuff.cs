using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Abilities.Buffs;

public class BaseDoTBuff : Buff
{
    protected const float DotTickInterval = 0.5f;

    protected float BaseDamage;
    protected DamageType BaseDamageType;
    protected DamageAbleComponent dac;
    private float accumulated;
    private float tickAccumulator;
    internal Branch Path;
    internal float Potency = 1;
    internal string OriginName { get; set; }

    internal void RecordReapplication(BaseDoTBuff added)
    {
        if (IsStackable || IsRefreshable) { Path = added.Path; Potency = added.Potency; }
        if ((IsStackable || IsRefreshable) && OriginName != added.OriginName) OriginName = null;
    }

    public BaseDoTBuff(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
    }

    protected override void InternalOnActivate()
    {
        Target.TryGetComponent(out dac);
    }

    protected override void InternalOnTick(float delta)
    {
        if (dac == null)
        {
            return;
        }

        tickAccumulator += delta;
        while (tickAccumulator >= DotTickInterval)
        {
            tickAccumulator -= DotTickInterval;
            ApplyDamageTick(DotTickInterval);
        }
    }

    protected virtual float GetDamageForTick(float tickDelta)
    {
        return (BaseDamage / Duration) * StackCount * tickDelta;
    }

    protected void ApplyDamageTick(float tickDelta)
    {
        var damagePoint = GetDamageForTick(tickDelta);
        if (damagePoint <= 0f)
        {
            return;
        }

        if (Caller is PlayerCharacter player) damagePoint *= (1 + player.StatBlock.GetStat(StatType.AilmentDamage) + Milestone.Intensity.For(player)) * player.ItemManagerComponent.Factor(Items.Chaos.EndlessAgony);
        var damage = new Damage { DamageNumber = damagePoint * Potency, AilmentChance = 0, Type = BaseDamageType };
        var ctx = new HitContext
        {
            Path = Path,
            SuppressAilments = true,
            Burning = this is BurnDebuff,
            Source = Caller,
            OriginName = OriginName,
            EffectName = DisplayName,
            Target = Target,
            Damages = new System.Collections.Generic.Dictionary<DamageType, Damage>()
            {
                { damage.Type, damage },
            }
        };
        var hit = new Hit(null, ctx);
        if (Target is PlayerCharacter victim)
        {
            var before = victim.HealthComponent.CurrentHealth;
            dac.ReceiveHit(hit);
            var loss = before - victim.HealthComponent.CurrentHealth;
            accumulated += loss;
            if (Caller is PlayerCharacter source)
                source.ItemManagerComponent.Emit("OnAilmentTick", ctx.Path, victim, loss, ctx);
        }
        else dac.ReceiveHit(hit);
    }

    protected override void InternalOnDeactivate()
    {
        if (RemainingDuration <= 0 && Caller is PlayerCharacter player && Target is PlayerCharacter victim)
            player.ItemManagerComponent.ExpireDot(victim, Path ?? new Branch(), accumulated);
        accumulated = 0;
        tickAccumulator = 0f;
    }
}
