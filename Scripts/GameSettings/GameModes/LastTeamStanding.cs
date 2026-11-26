using System.Collections.Generic;
using CardBase.Scripts.GameSettings;

public sealed class LastTeamStandingMode : IGameMode
{
    public bool TryFinishRound(IEnumerable<Team> teams, out Team winner)
    {
        winner = null;
        foreach (var team in teams)
        {
            if (!team.HasAlivePlayers()) continue;
            if (winner != null) return false;
            winner = team;
        }
        return true;
    }
}
