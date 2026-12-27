using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class ActionDraftTests
{
    private sealed class Probe(Func<bool> execute) : ICommand
    {
        public bool Execute() => execute();
    }

    private static ShipOrder Order(BattleReady ready, ShipAction action)
    {
        var ship = ready.Ships[0];
        return new ShipOrder(ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), 1, action);
    }

    private static BattleState Prepare(Func<bool> move, Func<bool> fire)
    {
        var source = BattleStateTests.CreateReady();
        var ready = source with
        {
            Settings = source.Settings with { InitialSpeed = 0 },
            Ships = [.. source.Ships.Select(s => s with { Speed = 0 })]
        };
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(),
            [new("late", 0, _ => new Probe(move), "position")],
            [new("late", 0, _ => new Probe(fire), "launch")]);
        var state = BattleState.FromRules(ready, rules);
        state.Orders.OpenTick(1);
        var sink = state.Orders.Bind(ready.Ships[0].PlayerId);
        foreach (var action in new ShipAction[] { new Fire(), new StartMove(), new Turn(90) })
            Assert.Equal(OrderStatus.Accepted, sink.Submit(Order(ready, action)).Status);
        return state;
    }

    [Fact]
    public void StartRollbackOnlyRestoresSpeedEvenWhenAnotherActionChangedTheShip()
    {
        var ready = BattleStateTests.CreateReady();
        var ship = ready.Ships[0] with { Speed = 0 };
        var draft = new TickDraft([ship], [default]);
        draft.RememberStart(0);
        draft.Events.Add(new BattleEvent(BattleEventKind.MovementStarted, ship.Id, ship.PlayerId));
        draft.Ships[0] = ship with { Speed = 50, HeadingDegrees = 90 };

        draft.RejectMove(0, OrderRejectionReason.CommandRejected);

        Assert.Equal(ship with { HeadingDegrees = 90 }, draft.Ships[0]);
        Assert.Equal(BattleEventKind.OrderRejected, Assert.Single(draft.Events).Kind);
    }

    [Fact]
    public void FirstMoveRefusalKeepsTurnAndShot()
    {
        var state = Prepare(() => false, () => true);
        var tick = state.Advance(1);
        Assert.Equal(state.InitialSnapshot.Ships[0] with { HeadingDegrees = 90 }, tick.Ships[0]);
        Assert.Equal(90, Assert.Single(tick.Rockets).HeadingDegrees);
        Assert.Equal(new[] { BattleEventKind.ShipTurned, BattleEventKind.OrderRejected,
            BattleEventKind.ShipFired, BattleEventKind.ObjectsMoved, BattleEventKind.BattleContinues },
            tick.Events.Select(e => e.Kind));
        Assert.Same(tick, state.Advance(1));
        Assert.Equal(tick.Ships[0], state.Advance(2).Ships[0]);
    }

    [Fact]
    public void LateShotRefusalDiscardsPendingRocketButKeepsMovement()
    {
        var state = Prepare(() => true, () => false);
        var tick = state.Advance(1);
        Assert.Equal(245, tick.Ships[0].Y);
        Assert.Empty(tick.Rockets);
        Assert.Empty(tick.RocketPaths);
        Assert.Equal(BattleEventKind.OrderRejected, tick.Events[2].Kind);
        Assert.DoesNotContain(tick.Events, e => e.Kind == BattleEventKind.ShipFired);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LateExceptionDropsWholeTick(bool duringShot)
    {
        var state = Prepare(() => throw new ApplicationException(),
            () => duringShot ? throw new ApplicationException() : true);
        Assert.Throws<ApplicationException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
        Assert.Equal(state.InitialSnapshot.Ships.AsSpan(), state.Ships.AsSpan());
        Assert.Empty(state.CurrentSnapshot.Events);
        Assert.Empty(state.CurrentSnapshot.Rockets);
        Assert.Throws<InvalidOperationException>(() => state.Orders.OpenTick(1));
    }

    [Fact]
    public void ComposedMoveCommitsRunAndWallFractionOnlyOnSuccess()
    {
        var ready = BattleStateTests.CreateReady();
        var ships = ready.Ships.ToArray();
        ships[0] = ships[0] with { X = 622, Speed = 20 };
        ships[1] = ships[1] with { Speed = 0 };
        var attempts = 0;
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(),
            [new("late", 0, target => new Probe(() =>
            {
                var adapter = Assert.IsType<ShipMotionAdapter>(target);
                attempts++;
                Assert.Equal(attempts == 1 ? 1 : 0.5, adapter.EndFraction);
                return attempts != 2;
            }), "position")], []);

        var draft = new TickDraft(ships, new MotionRun[2]);
        for (var tick = 1; tick <= 3; tick++)
        {
            draft = new TickDraft(draft.Ships, draft.Runs);
            new MotionStep(ready, rules, draft).Execute(new TickOrders(tick, [], []), [], TimeProvider.System);
            Assert.Equal(tick == 3 ? 625 : 624, draft.Ships[0].X);
            Assert.Equal(tick == 3 ? 0 : 20, draft.Ships[0].Speed);
            Assert.Equal(tick == 3 ? 0 : 1, draft.Runs[0].Steps);
        }
        Assert.Equal(3, attempts);
    }

    [Fact]
    public void MalformedInternalBatchCannotStartDrive()
    {
        var ready = BattleStateTests.CreateReady();
        var draft = new TickDraft(ready.Ships.ToArray(), new MotionRun[2]);
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands());
        var batch = new TickOrders(1, [Order(ready, null!)], []);
        Assert.Throws<InvalidOperationException>(() =>
            new MotionStep(ready, rules, draft).Execute(batch, [], TimeProvider.System));
        Assert.Empty(draft.Events);
    }
}
