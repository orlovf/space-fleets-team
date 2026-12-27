using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class OutcomeTests
{
    private static BattleReady Duel()
    {
        var ready = BattleStateTests.CreateReady();
        return ready with
        {
            Settings = ready.Settings with { InitialSpeed = 0 },
            Ships = [ready.Ships[0] with { Speed = 0 }, ready.Ships[1] with { X = 120, Speed = 0 }]
        };
    }

    private static ShipOrder Submit(BattleState state, int index, ShipAction action)
    {
        var ship = state.CurrentSnapshot.Ships[index];
        var order = new ShipOrder(state.CurrentSnapshot.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), state.CurrentSnapshot.Tick + 1, action);
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(order).Status);
        return order;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(1199)]
    [InlineData(1200)]
    public void BothLastShipsLostAtDifferentTimesStillDraw(int tick)
    {
        var clock = new Clock();
        var received = new List<BattleResult>();
        var state = new BattleState(Duel(), timeProvider: clock, onCompleted: received.Add);
        for (var i = 1; i < tick; i++)
            state.Advance(i);
        var before = state.CurrentSnapshot;
        Assert.Equal(BattleStatus.Active, before.Status);
        Assert.Empty(received);
        Assert.Equal(0, clock.Reads);
        state.Orders.OpenTick(tick);
        Submit(state, 1, new Fire());
        Submit(state, 0, new Fire());
        Submit(state, 0, new StartMove());

        var last = state.Advance(tick);
        var ships = last.Events.Where(e => e.Kind == BattleEventKind.ObjectsDestroyed && e.ShipId.HasValue).ToArray();
        Assert.Equal(2, ships.Length);
        Assert.Equal(23d / 30, ships[0].ContactFraction!.Value, 12);
        Assert.Equal(23d / 25, ships[1].ContactFraction!.Value, 12);
        Assert.Equal(new BattleEvent(BattleEventKind.Draw)
        {
            ResultReason = BattleResultReason.MutualDestruction
        }, last.Events[^2]);
        Assert.Equal(BattleEventKind.BattleEnded, last.Events[^1].Kind);
        Assert.All(last.Ships, ship => Assert.False(ship.IsActive));
        Assert.Same(last, state.Advance(tick));
        var result = Assert.Single(received);
        Assert.Same(result, last.Result);
        Assert.Equal(BattleOutcome.Draw, result.Outcome);
        Assert.Equal(BattleResultReason.MutualDestruction, result.Reason);
        Assert.Null(result.WinnerFleetId);
        Assert.Equal(1, clock.Reads);
        Assert.Null(before.Result);
        Assert.All(before.Ships, ship => Assert.True(ship.IsActive));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void WinnerIsPublishedOnceWithTheCommittedSnapshotAndClosedInput(int side)
    {
        var ready = Duel();
        var clock = new Clock();
        var received = new List<BattleResult>();
        BattleState state = null!;
        ShipOrder order = null!;
        state = new BattleState(ready, timeProvider: clock, onCompleted: result =>
        {
            received.Add(result);
            Assert.Same(result, state.CurrentSnapshot.Result);
            Assert.Equal(BattleStatus.Finished, state.CurrentSnapshot.Status);
            Assert.Equal(OrderStatus.Closed, state.Orders.Bind(order.PlayerId).Submit(order).Status);
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => state.Advance(2)).Message);
        });
        var first = state.Advance(1);
        Assert.Equal(BattleEventKind.BattleContinues, first.Events[^1].Kind);
        state.Orders.OpenTick(2);
        order = Submit(state, side, new Fire());
        var sink = state.Orders.Bind(order.PlayerId);
        var last = state.Advance(2);
        Assert.Equal(BattleEventKind.WinnerDetermined, last.Events[^2].Kind);
        Assert.Equal(order.FleetId, last.Events[^2].WinnerFleetId);
        Assert.Equal(BattleResultReason.Elimination, last.Events[^2].ResultReason);
        Assert.Equal(BattleEventKind.BattleEnded, last.Events[^1].Kind);
        Assert.Throws<InvalidOperationException>(() => state.Advance(1));
        Assert.Throws<InvalidOperationException>(() => state.Advance(3));
        Assert.Throws<InvalidOperationException>(() => state.Orders.OpenTick(3));
        Assert.Throws<InvalidOperationException>(() => state.Orders.CloseTick(2));
        Assert.All(sink.SubmitBatch([order, order with { OrderId = Guid.NewGuid(), TargetTick = 3 }]),
            receipt => Assert.Equal(OrderStatus.Closed, receipt.Status));
        Assert.Same(last, state.Advance(2));
        var result = Assert.Single(received);
        Assert.Same(result, state.Result);
        Assert.Equal(BattleOutcome.Victory, result.Outcome);
        Assert.Equal(new BattleResult(ready.Battle.BattleId, ready.Battle.Participants, ready.Battle.SelectedProfile.Key,
            2, BattleResultReason.Elimination, order.FleetId, DateTimeOffset.UnixEpoch), result);
        Assert.Equal(1, clock.Reads);
        Assert.Null(first.Result);
        Assert.Empty(first.RocketPaths);
        Assert.Empty(state.InitialSnapshot.Events);
    }

    [Fact]
    public void ReplayingTheSameInputsAndClockProducesEqualSnapshotsAndResults()
    {
        var ready = Duel();
        var original = new BattleState(ready, timeProvider: new Clock());
        var replay = new BattleState(ready, timeProvider: new Clock());
        original.Orders.OpenTick(1);
        var shot = Submit(original, 1, new Fire());
        var last = original.Advance(1);
        Assert.Null(replay.Result);
        replay.Orders.OpenTick(1);
        replay.Orders.Bind(shot.PlayerId).Submit(shot);
        var copy = replay.Advance(1);
        Assert.NotSame(last.Result, copy.Result);
        Assert.Equal(last, copy);
        Assert.Equal(last.GetHashCode(), copy.GetHashCode());
        Assert.NotEqual(last, last with { Result = null });
        var result = Assert.IsType<BattleResult>(last.Result);
        var a = result.Participants[0];
        var b = result.Participants[1];
        var cloned = result with { Participants = [a with { }, b with { }] };
        Assert.Equal(result, cloned);
        Assert.Equal(result.GetHashCode(), cloned.GetHashCode());
        Assert.False(result.Equals(null));
        Assert.NotEqual(result, result with { BattleId = default });
        Assert.NotEqual(result, result with { Participants = [b, a] });
        Assert.NotEqual(result, result with { Profile = result.Profile with { Version = result.Profile.Version + 1 } });
        Assert.NotEqual(result, result with { FinalTick = 2 });
        Assert.NotEqual(result, result with { Reason = BattleResultReason.TickLimit });
        Assert.NotEqual(result, result with { WinnerFleetId = a.FleetId });
        Assert.NotEqual(result, result with { CompletedAt = result.CompletedAt.AddTicks(1) });
    }

    [Fact]
    public void ConsumerFailureDoesNotRollBackOrRepublishTheResult()
    {
        var calls = 0;
        var state = new BattleState(Duel(), onCompleted: _ =>
        {
            calls++;
            throw new ApplicationException();
        });
        state.Orders.OpenTick(1);
        Submit(state, 0, new Fire());
        Assert.Throws<ApplicationException>(() => state.Advance(1));
        var final = state.CurrentSnapshot;
        Assert.Equal(BattleStatus.Finished, final.Status);
        Assert.Same(final, state.Advance(1));
        Assert.Throws<InvalidOperationException>(() => state.Advance(2));
        Assert.Equal(1, calls);
    }

    [Fact]
    public void ClockFailureBeforeCommitLeavesTheLastWholeTickAndNoResult()
    {
        var calls = 0;
        var state = new BattleState(Duel(), timeProvider: new FailingClock(), onCompleted: _ => calls++);
        var before = state.Advance(1);
        state.Orders.OpenTick(2);
        var shot = Submit(state, 1, new Fire());
        Assert.Throws<ApplicationException>(() => state.Advance(2));
        Assert.Same(before, state.CurrentSnapshot);
        Assert.Null(state.Result);
        Assert.Equal(0, calls);
        Assert.Equal(OrderStatus.Closed, state.Orders.Bind(shot.PlayerId).Submit(shot).Status);
        Assert.Throws<InvalidOperationException>(() => state.Advance(2));
    }

    [Fact]
    public void InvalidLimitCannotChangeTheVersionOneOutcomeTable()
    {
        var ready = Duel();
        var profile = ready.Battle.SelectedProfile with { MaxTicks = 1201 };
        Assert.Throws<ArgumentException>(() => new BattleState(ready with
        {
            Battle = ready.Battle with { SelectedProfile = profile }
        }));
    }

    private sealed class Clock : TimeProvider
    {
        internal int Reads { get; private set; }
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Reads++);
    }

    private sealed class FailingClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new ApplicationException();
    }
}
