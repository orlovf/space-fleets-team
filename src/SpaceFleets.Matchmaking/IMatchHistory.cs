using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public interface IMatchHistory
{
    // Counts distinct played BattleIds (victory or draw) for the unordered pair.
    int CountCompletedBattles(PlayerId first, PlayerId second);
}
