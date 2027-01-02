using System;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.LocalHost.Tests.InMemoryMatchHistoryTests;

namespace SpaceFleets.LocalHost.Tests;

public sealed class MatchHistoryValidationTests
{
    [Fact]
    public void RequiresValidIdentityProfileAndFinalTick()
    {
        var result = Victory();
        AssertInvalid(result,
            result with { BattleId = default },
            result with { Profile = default },
            result with { Profile = new RuleProfileKey(" ", 1) },
            result with { Profile = new RuleProfileKey("basic", 0) },
            result with { Profile = new RuleProfileKey("basic", -1) },
            result with { FinalTick = 0 },
            result with { FinalTick = 1201 });
    }

    [Fact]
    public void MutualDestructionOnTheFirstTickCountsAsOneMeeting()
    {
        var history = new InMemoryMatchHistory();
        var result = Victory() with
        {
            FinalTick = 1,
            Reason = BattleResultReason.MutualDestruction,
            WinnerFleetId = null
        };

        Assert.Equal(RecordStatus.Applied, history.Stage(result));
        Assert.Equal(RecordStatus.Applied, history.Record(result));
        Assert.Equal(RecordStatus.Duplicate, history.Record(result));
        Assert.Equal(1, history.CountCompletedBattles(result.Participants[1].PlayerId, result.Participants[0].PlayerId));
    }

    [Fact]
    public void RequiresTwoDistinctPlayersApplicationsAndFleetsWithPinnedBots()
    {
        var result = Victory();
        var first = result.Participants[0];
        var second = result.Participants[1];
        BattleResult WithSecond(BattleParticipant participant) => result with { Participants = [first, participant] };

        AssertInvalid(result,
            result with { Participants = default },
            result with { Participants = [] },
            result with { Participants = [first] },
            result with { Participants = [first, second, first] },
            result with { Participants = [null!, second] },
            WithSecond(null!),
            WithSecond(second with { PlayerId = default }),
            WithSecond(second with { ApplicationId = default }),
            WithSecond(second with { FleetId = default }),
            WithSecond(second with { PlayerId = first.PlayerId }),
            WithSecond(second with { ApplicationId = first.ApplicationId }),
            WithSecond(second with { FleetId = first.FleetId }),
            WithSecond(second with { Bot = null! }),
            WithSecond(second with { Bot = new BotRef(" ", "1") }),
            WithSecond(second with { Bot = new BotRef("pilot", "") }));
    }

    [Fact]
    public void OnlyAnEliminationHasAWinnerAndOnlyTheLastTickCanReachTheLimit()
    {
        var result = Victory();
        AssertInvalid(result,
            result with { WinnerFleetId = null },
            result with { WinnerFleetId = new FleetId(Guid.Empty) },
            result with { WinnerFleetId = new FleetId(Guid.Parse("aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee")) },
            result with { Reason = BattleResultReason.MutualDestruction },
            result with { Reason = BattleResultReason.TickLimit, FinalTick = 1200 },
            result with { Reason = BattleResultReason.TickLimit, FinalTick = 1199, WinnerFleetId = null },
            result with { Reason = (BattleResultReason)999, WinnerFleetId = null });
    }

    [Theory]
    [InlineData(BattleEndReason.InitializationFailed)]
    [InlineData(BattleEndReason.SimulationFailed)]
    public void TechnicalCompletionWithoutAResultCannotCreateAPlayedMeeting(BattleEndReason reason)
    {
        var result = Victory();
        var last = reason == BattleEndReason.SimulationFailed ? new BattleSnapshot(result.BattleId, 5, []) : null;
        var completion = new BattleCompletion(new BattleTermination(result.BattleId, reason), last);

        Assert.Null(completion.Result);
        AssertInvalid(result, completion.Result!);
    }

    private static void AssertInvalid(BattleResult valid, params BattleResult[] invalid)
    {
        foreach (var candidate in invalid)
        {
            var history = new InMemoryMatchHistory();
            Assert.Equal(RecordStatus.Invalid, history.Stage(candidate));
            Assert.Equal(RecordStatus.Invalid, history.Record(candidate));
            Assert.Equal(0, history.CountCompletedBattles(valid.Participants[0].PlayerId, valid.Participants[1].PlayerId));

            Assert.Equal(RecordStatus.Applied, history.Stage(valid));
            Assert.Equal(RecordStatus.Invalid, history.Record(candidate));
            Assert.Equal(RecordStatus.Applied, history.Record(valid));
            Assert.Equal(RecordStatus.Invalid, history.Stage(candidate));
            Assert.Equal(RecordStatus.Duplicate, history.Record(valid));
        }
    }
}
