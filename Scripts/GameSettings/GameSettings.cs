public sealed class GameModeSettings
{
    public int PlayerLimit { get; set; } = 8;
    public int PointsToWin { get; set; } = 0;
    public int PointsOnKill { get; set; } = 0;
    public int PointsOnRoundEnd { get; set; } = 0;
    public int CardsPerRound { get; set; } = 2;
    public bool FriendlyFire { get; set; }
    public bool EscalatingDraft { get; set; }
    internal int Draws(int round) => !EscalatingDraft ? CardsPerRound : round switch
    {
        1 or 4 or 5 => 4,
        2 or 3 => 3,
        6 or 7 => 5,
        _ => 6
    };

    public bool ChaosDraft { get; set; }
    
    public int CardLockCosts { get; set; } = 10;
    public int CardRerollCosts { get; set; } = 10;
    public bool ShowArenaPreview { get; set; } = true;
    public float BattleRoyaleStartDelaySeconds { get; set; } = 120f;
    public float BattleRoyaleShrinkSpeed { get; set; } = 35f;
    public float BattleRoyaleTrueDamagePerSecond { get; set; } = 8f;
    public float BattleRoyaleTargetMargin { get; set; } = 320f;
    public float BattleRoyaleFinalRadius { get; set; } = 360f;

    internal bool Valid() => PlayerLimit is >= 1 and <= 128 && CardsPerRound is >= 1 and <= 20 && PointsToWin is >= 1 and <= 10000 &&
        PointsOnKill is >= 0 and <= 1000 && PointsOnRoundEnd is >= 0 and <= 1000 &&
        BattleRoyaleStartDelaySeconds is >= 0 and <= 3600 && BattleRoyaleShrinkSpeed is > 0 and <= 5000 &&
        BattleRoyaleTrueDamagePerSecond is >= 0 and <= 1000 && CardLockCosts == 10 && CardRerollCosts == 10 &&
        BattleRoyaleTargetMargin == 320 && BattleRoyaleFinalRadius == 360;
}
