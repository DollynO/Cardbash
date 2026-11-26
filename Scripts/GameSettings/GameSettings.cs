public sealed class GameModeSettings
{
    public int PointsToWin { get; set; } = 0;
    public int PointsOnKill { get; set; } = 0;
    public int PointsOnRoundEnd { get; set; } = 0;
    public int CardsPerRound { get; set; } = 2;
    public bool FriendlyFire { get; set; }
    public bool ChaosDraft { get; set; }
    
    public int CardLockCosts { get; set; } = 10;
    public int CardRerollCosts { get; set; } = 10;
    public float BattleRoyaleStartDelaySeconds { get; set; } = 120f;
    public float BattleRoyaleShrinkSpeed { get; set; } = 35f;
    public float BattleRoyaleTrueDamagePerSecond { get; set; } = 8f;
    public float BattleRoyaleTargetMargin { get; set; } = 320f;
    public float BattleRoyaleFinalRadius { get; set; } = 360f;
}
