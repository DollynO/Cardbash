using System.Collections.Generic;
using CardBase.Scripts.GameSettings;

public enum MatchPhase { Loading, Draft, Combat, Results, Rewards }

public interface IGameMode
{
    bool TryFinishRound(IEnumerable<Team> teams, out Team winner);
}
