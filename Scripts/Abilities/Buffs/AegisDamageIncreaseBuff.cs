using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Abilities.Buffs;

public class AegisDamageIncreaseBuff : DamageIncreaseBuff
{
    internal float DamageBonus { get; init; } = .1f;

    public AegisDamageIncreaseBuff(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
        this.Guid = System.Guid.NewGuid().ToString("N");
        this.IsRefreshable = true;
        this.Description = "Short damage buff on a aegis proc.";
        this.DisplayName = "Impact surge";
        this.IconPath = "res://Sprites/SkillIcons/Holy/15_Holy_Shield.png";
        this.Duration = 3;
        this.BuffType = DamageType.Holy;
    }
    protected override void InternalOnActivate()
    {
        if (mods.Count == 0) AddAllDamageTypeModifiers(DamageBonus);
        base.InternalOnActivate();
    }
}
