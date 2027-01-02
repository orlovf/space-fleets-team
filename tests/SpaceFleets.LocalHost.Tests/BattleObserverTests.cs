using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.LocalHost.Tests;

public sealed class BattleObserverTests
{
    private static Guid Id(int number) => new(number, 0, 0, new byte[8]);
    private static readonly BattleId A = new(Id(100));
    private static readonly BattleId B = new(Id(200));

    internal static BattleParticipant Participant(int slot) => new(new PlayerId(Id(slot)),
        new ApplicationId(Id(10 + slot)), new FleetId(Id(20 + slot)), new BotRef("pilot", "v1"));

    private static BattleResult Victory() => new(A, [Participant(1), Participant(2)], new RuleProfileKey("basic", 2),
        2, BattleResultReason.Elimination, new FleetId(Id(21)), DateTimeOffset.UnixEpoch.AddMilliseconds(200));

    private static BattleResult Draw() => new(B, [Participant(3), Participant(4)], new RuleProfileKey("basic", 2),
        3, BattleResultReason.MutualDestruction, null, DateTimeOffset.UnixEpoch.AddMilliseconds(300));

    private static BattleSnapshot Frame(BattleId id, int tick, BattleResult? result = null)
    {
        var first = id == A ? 1 : 3;
        var left = Participant(first);
        var right = Participant(first + 1);
        return new BattleSnapshot(id, tick,
        [
            new ShipSnapshot(new ShipId(left.FleetId, 1), left.PlayerId, 100 + tick, 300, 0, 1, 20,
                result is null || result.WinnerFleetId == left.FleetId, null),
            new ShipSnapshot(new ShipId(right.FleetId, 1), right.PlayerId, 900 - tick, 300, 180, 1, 20,
                result is null, null)
        ])
        {
            Result = result
        };
    }

    [Fact]
    public void UnknownBattlesHaveNoFramesEvenWhenAnotherObserverKnowsTheId()
    {
        var observer = new BattleObserver();
        AssertEmpty(observer.GetTrace(A));
        observer.OnSnapshot(Frame(A, 0));
        AssertEmpty(observer.GetTrace(B));

        var other = new BattleObserver();
        AssertEmpty(other.GetTrace(A));
        other.OnSnapshot(Frame(A, 0));
        other.OnSnapshot(Frame(A, 1));
        Assert.Equal(Frame(A, 0), observer.GetTrace(A).Last);
        Assert.Equal(Frame(A, 1), other.GetTrace(A).Last);
    }

    private static void AssertEmpty(BattleTrace trace)
    {
        Assert.Empty(trace.Snapshots);
        Assert.Null(trace.Initial);
        Assert.Null(trace.Last);
        Assert.Null(trace.Final);
        Assert.Equal(TraceIssues.None, trace.Issues);
    }

    [Fact]
    public void InterleavedBattlesKeepTheirOwnOrderedFramesAndResults()
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(A, 0));
        observer.OnSnapshot(Frame(B, 0));
        observer.OnSnapshot(Frame(B, 1));
        observer.OnSnapshot(Frame(A, 1));
        observer.OnSnapshot(Frame(A, 2, Victory()));
        observer.OnSnapshot(Frame(B, 2));
        var ongoing = observer.GetTrace(B);
        Assert.Equal(Frame(B, 2), ongoing.Last);
        Assert.Null(ongoing.Final);
        observer.OnSnapshot(Frame(B, 3, Draw()));

        var a = observer.GetTrace(A);
        Assert.Equal(new[] { Frame(A, 0), Frame(A, 1), Frame(A, 2, Victory()) }, a.Snapshots);
        Assert.Equal(Frame(A, 0), a.Initial);
        Assert.Equal(Frame(A, 2, Victory()), a.Final);
        Assert.Equal(a.Final, a.Last);
        Assert.Equal(Victory(), a.Final?.Result);
        Assert.Equal(TraceIssues.None, a.Issues);

        var b = observer.GetTrace(B);
        Assert.Equal(new[] { Frame(B, 0), Frame(B, 1), Frame(B, 2), Frame(B, 3, Draw()) }, b.Snapshots);
        Assert.Equal(Frame(B, 0), b.Initial);
        Assert.Equal(Frame(B, 3, Draw()), b.Final);
        Assert.Equal(b.Final, b.Last);
        Assert.Equal(Draw(), b.Final?.Result);
        Assert.Equal(TraceIssues.None, b.Issues);
    }

    [Fact]
    public void InitialTraceRemainsImmutableAfterFurtherStepsAndExternalChanges()
    {
        var observer = new BattleObserver();
        ShipSnapshot[] source = [.. Frame(A, 0).Ships];
        observer.OnSnapshot(new BattleSnapshot(A, 0, [.. source]));
        var initial = observer.GetTrace(A);
        source[0] = source[0] with { X = 700 };
        IList<BattleSnapshot> frames = initial.Snapshots;
        Assert.Throws<NotSupportedException>(() => frames[0] = Frame(B, 0));
        observer.OnSnapshot(Frame(A, 1));
        observer.OnSnapshot(Frame(A, 2, Victory()));

        Assert.Equal(Frame(A, 0), Assert.Single(initial.Snapshots));
        Assert.Equal(Frame(A, 0), initial.Initial);
        Assert.Equal(Frame(A, 0), initial.Last);
        Assert.Null(initial.Final);
        Assert.Equal(Frame(A, 0), observer.GetTrace(A).Initial);
    }

    [Fact]
    public void StructuralCopiesEvenOfEarlierFramesAfterCompletionAreHarmless()
    {
        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(A, 0));
        observer.OnSnapshot(Frame(A, 1));
        observer.OnSnapshot(Frame(A, 1));
        observer.OnSnapshot(Frame(A, 2, Victory()));
        observer.OnSnapshot(Frame(A, 0));
        observer.OnSnapshot(Frame(A, 2, Victory()));

        var trace = observer.GetTrace(A);
        Assert.Equal(new[] { Frame(A, 0), Frame(A, 1), Frame(A, 2, Victory()) }, trace.Snapshots);
        Assert.Equal(TraceIssues.None, trace.Issues);
    }

    [Fact]
    public void ReplayingAnIndependentCopyPreservesOrderedEvents()
    {
        static BattleSnapshot Step() => Frame(A, 1) with
        {
            Events = [new BattleEvent(BattleEventKind.ObjectsMoved), new BattleEvent(BattleEventKind.BattleContinues)]
        };

        var observer = new BattleObserver();
        observer.OnSnapshot(Frame(A, 0));
        var expected = Step();
        foreach (var snapshot in new[] { Step(), Step() })
        {
            observer.OnSnapshot(snapshot);
            var trace = observer.GetTrace(A);
            Assert.Equal(TraceIssues.None, trace.Issues);
            Assert.Equal([Frame(A, 0), expected], trace.Snapshots);
            Assert.Equal<BattleEvent>(expected.Events, trace.Snapshots[1].Events);
        }
    }
}
