using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.Abilities.Buffs.DoTs;

public class Agony : BaseDoTBuff
{
    internal const string BuffId = "AD034034-42A9-4163-A448-5998214CB7ED";
    internal const float TotalDamage = 10;
    internal const float EffectDuration = 15;

    public Agony(IEntityComponent caller, IEntityComponent target) : base(caller, target)
    {
        this.Description = "Stackable debuff.";
        this.DisplayName = "Agony";
        this.IconPath = "res://Sprites/SkillIcons/Dark/7_Black_Label.png";
        this.Duration = EffectDuration;
        this.BaseDamage = TotalDamage;
        this.BaseDamageType = DamageType.Darkness;
        this.Guid = BuffId;
        this.BuffType = DamageType.Darkness;
        this.IsStackable = true;
        this.IsRefreshable = true;
        this.MaxStacks = 10;
    }

    public void SetStartingStacks(int amount)
    {
        this.StackCount = amount > 0 ? amount - 1 : 0;
    }
}
