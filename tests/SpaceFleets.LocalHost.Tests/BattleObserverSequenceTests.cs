using System;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.LocalHost.Tests;

public sealed class BattleObserverSequenceTests
{
    private static readonly BattleId Id = new(Guid.Parse("10000000-0000-0000-0000-000000000001"));
    private static readonly BattleId Other = new(Guid.Parse("20000000-0000-0000-0000-000000000002"));

    private static BattleSnapshot Frame(int tick) => new(Id, tick, []);

    private static BattleSnapshot End(int tick) => Frame(tick) with
    {
        Result = new BattleResult(Id, [BattleObserverTests.Participant(1), BattleObserverTests.Participant(2)],
            new RuleProfileKey("basic", 2), tick,
            BattleResultReason.MutualDestruction, null, DateTimeOffset.UnixEpoch)
    };

    [Fact]
    public void MissingStartIsNotReplacedByALaterFrame()
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(1));
        var trace = observer.GetTrace(Id);
        Assert.Null(trace.Initial);
        Assert.Equal(Frame(1), trace.Last);
        Assert.Null(trace.Final);
        Assert.Equal(TraceIssues.Gap, trace.Issues);

        observer.OnSnapshot(Frame(0));
        observer.OnSnapshot(Frame(2));
        var current = observer.GetTrace(Id);
        Assert.Null(current.Initial);
        Assert.Equal([Frame(1), Frame(2)], current.Snapshots);
        Assert.Equal(TraceIssues.Gap | TraceIssues.Late, current.Issues);
        Assert.Equal(TraceIssues.Gap, trace.Issues);
    }

    [Fact]
    public void FinalSurvivesAGapLateArrivalConflictingResultAndFurtherSteps()
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(0));
        observer.OnSnapshot(End(2));
        observer.OnSnapshot(End(2));
        var trace = observer.GetTrace(Id);
        Assert.Equal(TraceIssues.Gap, trace.Issues);
        Assert.Equal(End(2), trace.Final);

        observer.OnSnapshot(Frame(1));
        Assert.Equal(TraceIssues.Gap | TraceIssues.Late, observer.GetTrace(Id).Issues);
        observer.OnSnapshot(End(2) with { Result = End(2).Result! with { CompletedAt = DateTimeOffset.MaxValue } });
        observer.OnSnapshot(Frame(3));
        var current = observer.GetTrace(Id);
        Assert.Equal(TraceIssues.Gap | TraceIssues.Late | TraceIssues.Conflict | TraceIssues.AfterFinal, current.Issues);
        Assert.Equal([Frame(0), End(2)], current.Snapshots);
        Assert.Equal(End(2), current.Final);
        Assert.Equal(End(2), current.Last);
    }

    [Fact]
    public void AConflictCannotRewriteAnEarlierTickOrAffectAnotherBattle()
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(0));
        observer.OnSnapshot(Frame(0) with { BattleId = Other });
        observer.OnSnapshot(Frame(1));
        observer.OnSnapshot(Frame(0) with { Events = [new BattleEvent(BattleEventKind.ObjectsMoved)] });
        observer.OnSnapshot(End(2));

        var trace = observer.GetTrace(Id);
        Assert.Equal(TraceIssues.Conflict, trace.Issues);
        Assert.Equal([Frame(0), Frame(1), End(2)], trace.Snapshots);
        Assert.Equal(TraceIssues.None, observer.GetTrace(Other).Issues);
        Assert.Equal(Frame(0) with { BattleId = Other }, Assert.Single(observer.GetTrace(Other).Snapshots));
    }

    [Fact]
    public void MissingAddressIsRejectedBeforeStorage()
    {
        var observer = new BattleObserver();
        Assert.Throws<ArgumentNullException>(() => observer.OnSnapshot(null!));
        Assert.Throws<ArgumentException>(() => observer.OnSnapshot(Frame(0) with { BattleId = default }));
        Assert.Empty(observer.GetTrace(default).Snapshots);
    }

    [Fact]
    public void InvalidTickOrMismatchedResultCannotCloseTheTrace()
    {
        BattleSnapshot[] invalid =
        [
            Frame(-1), Frame(1200), End(1201), End(0), End(1) with { Tick = 2 },
            End(1) with { Result = End(1).Result! with { BattleId = Other } }
        ];
        foreach (var frame in invalid)
        {
            var observer = new BattleObserver();
            observer.OnSnapshot(frame);
            Assert.Empty(observer.GetTrace(Id).Snapshots);
            Assert.Equal(TraceIssues.Invalid, observer.GetTrace(Id).Issues);

            observer.OnSnapshot(Frame(0));
            observer.OnSnapshot(End(1));
            Assert.Equal(End(1), observer.GetTrace(Id).Final);
            Assert.Equal(TraceIssues.Invalid, observer.GetTrace(Id).Issues);
            Assert.Equal(TraceIssues.None, observer.GetTrace(Other).Issues);
        }
    }

    [Fact]
    public void FullTraceIncludesEveryIntermediateTick()
    {
        var observer = new BattleObserver();
        for (var tick = 0; tick < 1200; tick++)
            observer.OnSnapshot(Frame(tick));
        observer.OnSnapshot(End(1200));

        var trace = observer.GetTrace(Id);
        Assert.Equal(TraceIssues.None, trace.Issues);
        Assert.Equal(1201, trace.Snapshots.Count);
        for (var tick = 0; tick < 1200; tick++)
            Assert.Equal(Frame(tick), trace.Snapshots[tick]);
        Assert.Equal(End(1200), trace.Final);
    }

    [Fact]
    public void LastAllowedTickCanBeTheOnlyReceivedFrame()
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(End(1200));
        var trace = observer.GetTrace(Id);
        Assert.Equal(TraceIssues.Gap, trace.Issues);
        Assert.Null(trace.Initial);
        Assert.Equal(End(1200), trace.Final);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void InvalidResultPreservesExistingFramesAndIssues(bool finished)
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(0));
        observer.OnSnapshot(Frame(1));
        observer.OnSnapshot(finished ? End(3) : Frame(3));
        Assert.Equal(TraceIssues.Gap, observer.GetTrace(Id).Issues);

        observer.OnSnapshot(End(3) with { Tick = 4 });
        var trace = observer.GetTrace(Id);
        var last = finished ? End(3) : Frame(3);
        Assert.Equal([Frame(0), Frame(1), last], trace.Snapshots);
        Assert.Equal(Frame(0), trace.Initial);
        Assert.Equal(last, trace.Last);
        Assert.Equal(finished ? End(3) : null, trace.Final);
        Assert.Equal(TraceIssues.Gap | TraceIssues.Invalid, trace.Issues);

        if (!finished)
        {
            observer.OnSnapshot(End(4));
            var completed = observer.GetTrace(Id);
            Assert.Equal([Frame(0), Frame(1), Frame(3), End(4)], completed.Snapshots);
            Assert.Equal(End(4), completed.Final);
            Assert.Equal(TraceIssues.Gap | TraceIssues.Invalid, completed.Issues);
        }
    }
}
