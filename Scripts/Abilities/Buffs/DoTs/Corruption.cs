using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Abilities.Buffs.DoTs;

public class Corruption : BaseDoTBuff
{
    internal const string BuffId = "899B90A4-5502-4C87-83C8-003706AC9B03";

    internal const float TotalDamage = 30;
    internal const float EffectDuration = 10;

    public Corruption(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
        this.Description = ".";
        this.DisplayName = "Corruption";
        this.IconPath = "res://Sprites/SkillIcons/Dark/17_The power_of_darkness.png";
        this.Duration = EffectDuration;
        this.BaseDamage = TotalDamage;
        this.BaseDamageType = DamageType.Darkness;
        this.Guid = BuffId;
        this.BuffType = DamageType.Darkness;
        this.IsStackable = false;
        this.IsRefreshable = false;
    }
}
