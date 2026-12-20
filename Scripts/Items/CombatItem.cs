using CardBase.Scripts.Abilities;
using CardBase.Scripts.GameSettings;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts.Items;

public sealed class CombatItem : Item
{
    internal CombatItem(string guid) : base(guid)
    {
        ApplyGameplayConfig(GameplayConfigManager.GetEntry(GameplayConfigKind.Item, guid));
    }

    internal override StatModifier PickModifier => null;
    public override void ApplyItem(IEntityComponent target) => RefreshCopies(target);
    public override void RemoveItem(IEntityComponent target) => RefreshCopies(target);

    private static void RefreshCopies(IEntityComponent target)
    {
        if (target.TryGetComponent(out ItemManagerComponent inventory)) inventory.RefreshCombatItems();
    }

    internal static void SpawnEcho(PlayerCharacter player, Ability ability, AbilityVolumeStats strike,
        AbilityVolume original, int copies)
    {
        var cast = original.CastEffects ??= new AbilityCastEffects();
        var damage = (float)ability.BaseDamage * GameplayConfigManager.GetItemParam(ItemIds.EchoHammer, "damageFraction", .25f);
        var imprint = new AbilityVolumeStats
        {
            Owner = player,
            IsStationary = true,
            StationaryPosition = original.GlobalPosition,
            Direction = Vector2.Right.Rotated(original.GlobalRotation),
            Shape = strike.Shape,
            Angle = strike.Angle,
            AngleOffset = strike.AngleOffset,
            Radius = strike.Radius,
            Width = strike.Width,
            BaseDamageType = ability.BaseType,
            DamageTypePercentages = strike.DamageTypePercentages,
            ActivationTime = GameplayConfigManager.GetItemParam(ItemIds.EchoHammer, "repeatInterval", .4f),
            CanAffectOwner = false,
            Callbacks = new AbilityVolumeCallbacks(),
        };
        var wave = 0;
        imprint.Callbacks.OnActivation = (targets, volume) =>
        {
            wave++;
            foreach (var target in targets)
            {
                // A single repeat of a multi-arc strike can only hit each target once.
                if (target is Node node && cast.Spend($"echo_{wave}_{node.GetInstanceId()}", 1, 1) > 0)
                    DealItemHit(ability, "Echo Hammer", target, volume, damage);
            }
            if (wave < copies && player.Match.Phase == MatchPhase.Combat && player.IsTargetable)
                player.Match.AbilitySpawner.SpawnAbilityVolume(imprint, prepared: true)?.InheritCastEffects(original);
        };
        player.Match.AbilitySpawner.SpawnAbilityVolume(imprint, prepared: true)?.InheritCastEffects(original);
    }

    internal static void DealItemHit(Ability ability, string itemName, IEntityComponent target,
        AbilityVolume volume, float damage)
    {
        if (damage <= 0 || !target.TryGetComponent(out DamageAbleComponent receiver)) return;
        receiver.ReceiveHit(new Hit(volume, new HitContext
        {
            Source = volume.Caster,
            OriginName = ability.DisplayName,
            EffectName = itemName,
            Target = target,
            Damages = new() { [ability.BaseType] = new Damage { Type = ability.BaseType, DamageNumber = damage } },
        }));
    }
}
