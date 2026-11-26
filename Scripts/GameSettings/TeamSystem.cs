using System.Collections.Generic;
using System.Linq;
using CardBase.Scripts.PlayerScripts;

namespace CardBase.Scripts.GameSettings;

public sealed class TeamSystem
{
    public Dictionary<int, Team> Teams { get; } = new();

    public void Add(PlayerCharacter player)
    {
        if (!Teams.TryGetValue(player.TeamId, out var team))
        {
            team = new Team { TeamId = player.TeamId };
            Teams.Add(team.TeamId, team);
        }
        team.Players.Add(player);
    }

    public void Remove(PlayerCharacter player)
    {
        if (!Teams.TryGetValue(player.TeamId, out var team)) return;
        team.Players.Remove(player);
        if (team.Players.Count == 0) Teams.Remove(team.TeamId);
    }
}

public class Team
{
    public List<PlayerCharacter> Players { get; } = new();
    public int TeamId { get; init; }
    public bool HasAlivePlayers() => Players.Any(p => p.IsTargetable);
}
