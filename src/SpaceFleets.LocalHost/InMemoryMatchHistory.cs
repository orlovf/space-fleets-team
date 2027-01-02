using System.Collections.Generic;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;

namespace SpaceFleets.LocalHost;

// One sequential owner registers completed games and runs matchmaking.
public sealed class InMemoryMatchHistory : IMatchHistory, IBattleResultSink
{
    private readonly Dictionary<BattleId, (BattleResult Result, bool Recorded)> games = new();

    // A played game counts immediately, even before the first delivery attempt.
    internal RecordStatus Stage(BattleResult result) => Store(result, record: false);

    public RecordStatus Record(BattleResult result) => Store(result, record: true);

    private RecordStatus Store(BattleResult result, bool record)
    {
        if (result is null || !IsValid(result))
            return RecordStatus.Invalid;

        var id = result.BattleId;
        if (games.TryAdd(id, (result, record)))
            return RecordStatus.Applied;

        var existing = games[id];
        if (existing.Result != result)
            return RecordStatus.Conflict;
        if (!record || existing.Recorded)
            return RecordStatus.Duplicate;

        games[id] = (existing.Result, true);
        return RecordStatus.Applied;
    }

    public int CountCompletedBattles(PlayerId first, PlayerId second)
    {
        var count = 0;
        foreach (var game in games.Values)
        {
            var a = game.Result.Participants[0].PlayerId;
            var b = game.Result.Participants[1].PlayerId;
            if ((a == first && b == second) || (a == second && b == first))
                count++;
        }
        return count;
    }

    private static bool IsValid(BattleResult result)
    {
        if (result.BattleId == default || string.IsNullOrWhiteSpace(result.Profile.ProfileId) ||
            result.Profile.Version <= 0 || result.FinalTick is < 1 or > 1200 ||
            result.Participants.IsDefault || result.Participants.Length != 2)
            return false;

        var first = result.Participants[0];
        var second = result.Participants[1];
        if (!IsComplete(first) || !IsComplete(second) ||
            first.PlayerId == second.PlayerId || first.ApplicationId == second.ApplicationId || first.FleetId == second.FleetId)
            return false;

        return result.Reason switch
        {
            BattleResultReason.Elimination => result.WinnerFleetId is { } winner &&
                (winner == first.FleetId || winner == second.FleetId),
            BattleResultReason.MutualDestruction => result.WinnerFleetId is null,
            BattleResultReason.TickLimit => result.FinalTick == 1200 && result.WinnerFleetId is null,
            _ => false
        };
    }

    private static bool IsComplete(BattleParticipant? participant) =>
        participant is not null &&
        participant.PlayerId != default &&
        participant.ApplicationId != default &&
        participant.FleetId != default &&
        participant.Bot is not null &&
        !string.IsNullOrWhiteSpace(participant.Bot.BotId) &&
        !string.IsNullOrWhiteSpace(participant.Bot.Version);
}
