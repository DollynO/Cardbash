using System.Linq;
using CardBase.Scripts;
using CardBase.Scripts.GameSettings;
using Godot;

public partial class GameFlowController : Node
{
    private readonly GameManager match;
    private readonly IGameMode mode;
    public MatchPhase Phase { get; private set; }
    private int round;
    private int draw;
    private bool roundCheckQueued;

    public GameFlowController(GameManager match, IGameMode mode)
    {
        this.match = match;
        this.mode = mode;
    }

    public override void _Ready()
    {
        SetProcess(false);
    }

    public void Start()
    {
        if (Phase != MatchPhase.Loading) return;
        BeginRound(null);
    }

    private void BeginRound(Team winner)
    {
        round++;
        draw = 0;
        if (round > 1)
        {
            match.RoundRewards.ClearArenaRule();
            match.RespawnPlayers();
        }
        foreach (var player in match.GetPlayers()) player.RoundReset(round);
        if (round > 1) match.RoundRewards.Award(round, winner);
        if (match.RoundRewards.HasPendingOffers())
        {
            PublishPhase(MatchPhase.Rewards);
            match.RoundRewards.RevealOffers();
        }
        else
        {
            StartDraft();
        }
    }

    private void StartDraft()
    {
        PublishPhase(MatchPhase.Draft);
        BeginDraw();
    }

    private void BeginDraw()
    {
        draw++;
        match.CardSystem.DrawCards(5, round, draw);
    }

    public override void _Process(double delta)
    {
        if (Phase == MatchPhase.Rewards)
        {
            if (!match.RoundRewards.HasPendingOffers()) StartDraft();
            return;
        }

        if (match.CardSystem.HasPendingPicks) return;
        match.CardSystem.ApplyPicks();
        if (draw < match.Settings.Draws(round))
        {
            BeginDraw();
            return;
        }

        match.CardSystem.ExpireFreeRerolls();
        match.RoundRewards.ApplyArenaRule();
        foreach (var player in match.GetPlayers()) player.RoundStart();
        match.StartBattleRoyaleArea();
        PublishPhase(MatchPhase.Combat);
        RequestRoundCheck();
    }

    public void RequestRoundCheck()
    {
        if (Phase != MatchPhase.Combat || roundCheckQueued) return;
        roundCheckQueued = true;
        Callable.From(CheckRound).CallDeferred();
    }

    private void CheckRound()
    {
        roundCheckQueued = false;
        if (!IsInsideTree() || Phase != MatchPhase.Combat
            || !mode.TryFinishRound(match.TeamSystem.Teams.Values, out var winner)) return;

        match.StopBattleRoyaleArea();
        match.AbilitySpawner.ClearSpawns();
        match.MatchEvents.EmitRoundEnd(new MatchEventArgs(round));
        match.ScoreSystem.AddToTeamScore(winner, match.Settings.PointsOnRoundEnd);
        var winners = match.TeamSystem.Teams.Values
            .Where(team => match.ScoreSystem.GetTeamScore(team) >= match.Settings.PointsToWin)
            .Select(team => team.TeamId).ToArray();
        if (winners.Length > 0) PublishPhase(MatchPhase.Results, winners);
        else BeginRound(winner);
    }

    private void PublishPhase(MatchPhase phase, int[] winners = null)
    {
        Rpc(MethodName.ReceivePhase, (int)phase, round, winners ?? System.Array.Empty<int>());
    }

    [Rpc(CallLocal = true, TransferMode = MultiplayerPeer.TransferModeEnum.Reliable)]
    private void ReceivePhase(int phase, int roundNumber, int[] winners)
    {
        var previousPhase = Phase;
        Phase = (MatchPhase)phase;
        if (Multiplayer.IsServer() && previousPhase != Phase &&
            (previousPhase == MatchPhase.Combat || Phase == MatchPhase.Combat))
            foreach (var player in match.GetPlayers())
                player.ItemManagerComponent.Emit(Phase == MatchPhase.Combat ? "OnCombatStart" : "OnCombatEnd", amount: 1);
        // A client owns its input synchronizer. Start relaying only after all peers have its node.
        var local = match.GetPlayerCharacter(Multiplayer.GetUniqueId());
        if (local != null && !Multiplayer.IsServer()) local.PlayerInput.PublicVisibility = Phase != MatchPhase.Results;
        SetProcess(Multiplayer.IsServer() && (Phase is MatchPhase.Draft or MatchPhase.Rewards));
        round = roundNumber;
        var events = match.MatchEvents;
        var args = new MatchEventArgs(round);
        if (Phase == MatchPhase.Draft) events.EmitRoundStart(args);
        if (Phase == MatchPhase.Combat) events.EmitGamePhaseStarted(args);
        if (Phase == MatchPhase.Results) events.EmitMatchEnd(args);
        match.Hud?.ShowMatchPhase(Phase, round, winners);
        if (Phase == MatchPhase.Results)
        {
            match.ProcessMode = ProcessModeEnum.Disabled;
            if (Multiplayer.IsServer()) SceneManager.Instance.Network.FinishMatch();
        }
    }
}
