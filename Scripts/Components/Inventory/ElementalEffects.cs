using System.Collections.Generic;
using CardBase.Scripts.Abilities;
using CardBase.Scripts.Abilities.Buffs;
using CardBase.Scripts.PlayerScripts;
using Godot;

namespace CardBase.Scripts;

public partial class ItemManagerComponent
{
    private readonly Dictionary<string, (double end, float power)> effects = new();
    private double combatTime;
    private Vector2 facing;
    private float counterDamage, counterRadius;

    internal void Status(string name, float duration, float power)
    {
        if (Effect("Antitoxin") > 0 && name is "Wither" or "Corrode" or "Weaken") return;
        effects[name] = (combatTime + duration, power);
    }

    internal float Effect(string name) => effects.TryGetValue(name, out var value) && value.end > combatTime ? value.power : 0;

    internal void Guard(DamageType type, float duration, float power, Vector2 direction, float damage, float radius)
    {
        switch (type)
        {
            case DamageType.Physical:
                facing = direction;
                Status("Brace", duration, power);
                break;
            case DamageType.Poison:
                foreach (var poison in OwnerPlayer.BuffManagerComponent.GetActiveBuffs<PoisonDebuff>()) poison.RemainingDuration = 0;
                Status("Antitoxin", duration, power);
                break;
            case DamageType.Darkness:
                Status("Veil", duration, power);
                break;
            default:
                counterDamage = damage;
                counterRadius = radius;
                Status(type == DamageType.Fire ? "Cinder" : "Static", duration, power);
                break;
        }
    }

    private float GuardDamage(PlayerCharacter attacker, float amount)
    {
        var owner = OwnerPlayer;
        if (Effect("Static") > 0)
        {
            effects.Remove("Static");
            attacker.HealthComponent.ApplyDamage(new Damage { Type = DamageType.Lightning, DamageNumber = counterDamage }, owner, "Static Guard");
            return 0;
        }
        if (Effect("Cinder") > 0)
        {
            effects.Remove("Cinder");
            owner.Match.AbilitySpawner.Pulse(owner, owner.GlobalPosition, counterRadius, true, target =>
            {
                if (target.TeamId != owner.TeamId) target.BuffManagerComponent.ApplyBuff(new BurnDebuff(owner, target));
            });
            return 0;
        }
        if (Effect("Veil") is > 0 and var veil)
        {
            attacker.ItemManagerComponent.Status("Weaken", 2, veil);
            amount *= 1 - veil;
        }
        if (facing.Dot(owner.GlobalPosition.DirectionTo(attacker.GlobalPosition)) > 0) amount *= 1 - Effect("Brace");
        return amount;
    }
}
