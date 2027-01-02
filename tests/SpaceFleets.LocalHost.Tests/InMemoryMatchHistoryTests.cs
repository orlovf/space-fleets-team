using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.LocalHost.Tests;

public sealed class InMemoryMatchHistoryTests
{
    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);

    private static readonly PlayerId A = new(Id(1));
    private static readonly PlayerId B = new(Id(2));
    private static readonly PlayerId C = new(Id(3));

    private static BattleParticipant Participant(PlayerId player, int slot) =>
        new(player, new ApplicationId(Id(10 + slot)), new FleetId(Id(20 + slot)), new BotRef("pilot", "v1"));

    internal static BattleResult Victory() => new(new BattleId(Id(100)), [Participant(A, 1), Participant(B, 2)],
        new RuleProfileKey("basic", 2), 28, BattleResultReason.Elimination, new FleetId(Id(21)), DateTimeOffset.UnixEpoch);

    [Fact]
    public void EmptyHistoryAndSeparateInstancesDoNotSharePlayedBattles()
    {
        var first = new InMemoryMatchHistory();
        var second = new InMemoryMatchHistory();
        Assert.Equal(0, first.CountCompletedBattles(A, B));
        Assert.Equal(RecordStatus.Applied, first.Stage(Victory()));
        Assert.Equal(0, second.CountCompletedBattles(B, A));
        Assert.Equal(RecordStatus.Applied, second.Record(Victory()));
        Assert.Equal(RecordStatus.Applied, first.Record(Victory()));
        Assert.Equal(1, first.CountCompletedBattles(A, B));
        Assert.Equal(1, second.CountCompletedBattles(A, B));
    }

    [Fact]
    public void VictoriesAndBothKindsOfDrawCountByUnorderedPairAcrossProfiles()
    {
        var history = new InMemoryMatchHistory();
        IMatchHistory reader = history;
        IBattleResultSink sink = history;
        var draw = Victory() with
        {
            BattleId = new BattleId(Id(101)),
            Participants = [Participant(B, 3), Participant(A, 4) with { Bot = new BotRef("pilot", "v2") }],
            Profile = new RuleProfileKey("extended-fuel", 1),
            Reason = BattleResultReason.MutualDestruction,
            WinnerFleetId = null
        };
        var limit = draw with
        {
            BattleId = new BattleId(Id(102)),
            Participants = [Participant(A, 5), Participant(C, 6)],
            Reason = BattleResultReason.TickLimit,
            FinalTick = 1200
        };

        Assert.Equal(RecordStatus.Applied, sink.Record(Victory()));
        Assert.Equal(RecordStatus.Applied, sink.Record(draw));
        Assert.Equal(RecordStatus.Applied, sink.Record(limit));
        Assert.Equal(2, reader.CountCompletedBattles(A, B));
        Assert.Equal(2, reader.CountCompletedBattles(B, A));
        Assert.Equal(1, reader.CountCompletedBattles(A, C));
        Assert.Equal(1, reader.CountCompletedBattles(C, A));
        Assert.Equal(0, reader.CountCompletedBattles(B, C));
        Assert.Equal(0, reader.CountCompletedBattles(A, A));
    }

    [Fact]
    public void TheSameCandidatesSeeThePlayedPairBeforeAndAfterRecording()
    {
        var history = new InMemoryMatchHistory();
        var result = Victory();
        var excluded = new HashSet<(ApplicationId, ApplicationId)>();
        ApplicationSnapshot Request(PlayerId player, int number) =>
            new(new ApplicationId(Id(30 + number)), player, [result.Profile], DateTimeOffset.UnixEpoch.AddSeconds(number));
        var a = Request(A, 1);
        var b = Request(B, 2);
        var c = Request(C, 3);
        ApplicationSnapshot? Opponent() =>
            MatchSelector.Select([a, b, c], excluded, history, LocalBattleSetup.Profiles)?.Second;

        Assert.Equal(b, Opponent());
        Assert.Equal(RecordStatus.Applied, history.Stage(result));
        Assert.Equal(c, Opponent());
        Assert.Equal(RecordStatus.Applied, history.Record(result));
        Assert.Equal(RecordStatus.Duplicate, history.Record(Victory()));
        Assert.Equal(c, Opponent());

        // One meeting each restores the tie, so the earlier application wins.
        var winner = Participant(C, 4);
        var other = result with
        {
            BattleId = new BattleId(Id(103)),
            Participants = [Participant(A, 3), winner],
            WinnerFleetId = winner.FleetId
        };
        Assert.Equal(RecordStatus.Applied, history.Stage(other));
        Assert.Equal(b, Opponent());
    }

    [Fact]
    public void StagingAndRedeliveryAfterLostReplyCountOneBattle()
    {
        var history = new InMemoryMatchHistory();
        var result = Victory();
        Assert.Equal(RecordStatus.Applied, history.Stage(result));
        Assert.Equal(RecordStatus.Duplicate, history.Stage(Victory()));
        Assert.Equal(1, history.CountCompletedBattles(A, B));
        Assert.Equal(1, history.CountCompletedBattles(B, A));

        // The receiver applied the write, but the caller never saw its reply.
        _ = history.Record(result);
        Assert.Equal(1, history.CountCompletedBattles(A, B));
        Assert.Equal(RecordStatus.Duplicate, history.Stage(result));
        Assert.Equal(RecordStatus.Duplicate, history.Record(Victory()));
        Assert.Equal(1, history.CountCompletedBattles(B, A));
    }

    [Fact]
    public void FreshParticipantArraysAndBotInstancesAreIdenticalOnReplay()
    {
        var history = new InMemoryMatchHistory();
        var result = Victory();
        var copy = Victory();
        Assert.NotSame(result.Participants[0], copy.Participants[0]);
        Assert.NotSame(result.Participants[1].Bot, copy.Participants[1].Bot);
        Assert.Equal(RecordStatus.Applied, history.Record(result));
        Assert.Equal(RecordStatus.Duplicate, history.Record(result));
        Assert.Equal(RecordStatus.Duplicate, history.Record(copy));
        Assert.Equal(RecordStatus.Duplicate, history.Stage(copy));
        Assert.Equal(RecordStatus.Duplicate, history.Record(result));
        Assert.Equal(1, history.CountCompletedBattles(A, B));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ConflictsKeepTheOriginalAndItsRecordingState(bool recorded)
    {
        var history = new InMemoryMatchHistory();
        var original = Victory();
        var left = original.Participants[0];
        var right = original.Participants[1];
        Assert.Equal(RecordStatus.Applied, history.Stage(original));
        if (recorded)
            Assert.Equal(RecordStatus.Applied, history.Record(original));

        BattleResult[] alternatives =
        [
            original with { Participants = [right, left] },
            original with { Participants = [left, right with { PlayerId = C }] },
            original with { Participants = [left with { ApplicationId = new ApplicationId(Id(15)) }, right] },
            original with { Participants = [left, right with { FleetId = new FleetId(Id(25)) }] },
            original with { Participants = [left with { Bot = new BotRef("other", "v1") }, right] },
            original with { Participants = [left, right with { Bot = new BotRef("pilot", "v2") }] },
            original with { Profile = new RuleProfileKey("other", 2) },
            original with { Profile = new RuleProfileKey("basic", 3) },
            original with { FinalTick = 29 },
            original with { WinnerFleetId = right.FleetId },
            original with { CompletedAt = original.CompletedAt.AddTicks(1) }
        ];
        foreach (var alternative in alternatives)
        {
            Assert.Equal(RecordStatus.Conflict, history.Stage(alternative));
            Assert.Equal(RecordStatus.Conflict, history.Record(alternative));
            Assert.Equal(RecordStatus.Duplicate, history.Stage(original));
        }

        Assert.Equal(0, history.CountCompletedBattles(A, C));
        Assert.Equal(1, history.CountCompletedBattles(A, B));
        Assert.Equal(recorded ? RecordStatus.Duplicate : RecordStatus.Applied, history.Record(Victory()));
        Assert.Equal(RecordStatus.Duplicate, history.Record(original));
    }

    [Fact]
    public void ChangingOnlyTheReasonOfALastTickDrawIsAConflict()
    {
        var history = new InMemoryMatchHistory();
        var draw = Victory() with { FinalTick = 1200, WinnerFleetId = null, Reason = BattleResultReason.TickLimit };
        Assert.Equal(RecordStatus.Applied, history.Record(draw));
        Assert.Equal(RecordStatus.Conflict, history.Record(draw with { Reason = BattleResultReason.MutualDestruction }));
        Assert.Equal(RecordStatus.Duplicate, history.Record(draw));
        Assert.Equal(1, history.CountCompletedBattles(A, B));
    }
}
