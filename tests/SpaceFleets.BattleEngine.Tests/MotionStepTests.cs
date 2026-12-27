using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class MotionStepTests
{
    private static BattleReady Ready(double speed = 0)
    {
        var ready = BattleStateTests.CreateReady();
        return ready with
        {
            Settings = ready.Settings with { InitialSpeed = speed },
            Ships = [ready.Ships[0] with { Speed = speed }, ready.Ships[1] with { Speed = speed }]
        };
    }

    internal static BattleReady WithSecondRow(BattleReady ready)
    {
        static ShipSnapshot Second(ShipSnapshot ship) =>
            ship with { Id = new ShipId(ship.Id.FleetId, 2), Y = 320 };
        var left = ready.Ships[0];
        var right = ready.Ships[1];
        return ready with
        {
            Settings = ready.Settings with { ShipsPerFleet = 2 },
            Ships = [left, Second(left), right, Second(right)]
        };
    }

    private static ShipOrder Submit(BattleState state, ShipAction action, int index = 0)
    {
        var ship = state.Ships[index];
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId,
            ship.Id, Guid.NewGuid(), state.CurrentSnapshot.Tick + 1, action);
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(order).Status);
        return order;
    }

    [Fact]
    public void TurnBeforeStartAndContinuousMotionUseNewCourseImmediately()
    {
        var state = new BattleState(Ready());
        var initial = state.InitialSnapshot;
        state.Orders.OpenTick(1);
        var start = Submit(state, new StartMove());
        var turn = Submit(state, new Turn(-90));
        var first = state.Advance(1);
        Assert.Equal(1, first.Tick);
        Assert.Equal(initial.Ships[0] with { HeadingDegrees = 270, Speed = 50, Y = 235 }, first.Ships[0]);
        Assert.Equal(initial.Ships[1], first.Ships[1]);
        Assert.Equal(new[]
        {
            new BattleEvent(BattleEventKind.ShipTurned, turn.ShipId, turn.PlayerId, turn.OrderId),
            new BattleEvent(BattleEventKind.MovementStarted, start.ShipId, start.PlayerId, start.OrderId),
            new BattleEvent(BattleEventKind.ObjectsMoved),
            new BattleEvent(BattleEventKind.BattleContinues)
        }, first.Events);
        var second = state.Advance(2);
        Assert.Equal(230, second.Ships[0].Y);
        Assert.Equal(new[] { BattleEventKind.ObjectsMoved, BattleEventKind.BattleContinues },
            second.Events.Select(e => e.Kind));
        Assert.Equal(235, first.Ships[0].Y);
        Assert.Equal(240, initial.Ships[0].Y);
        Assert.Empty(initial.Events);
        Assert.Equal(state.Ready.Ships[0], initial.Ships[0]);
    }

    [Fact]
    public void MovingShipKeepsInitialSpeedAndRejectsAnotherStart()
    {
        var state = new BattleState(Ready(7.5));
        state.Orders.OpenTick(1);
        var start = Submit(state, new StartMove(), 1);
        Submit(state, new Turn(180), 1);
        var snapshot = state.Advance(1);
        Assert.Equal(80.75, snapshot.Ships[0].X);
        Assert.Equal(560.75, snapshot.Ships[1].X);
        Assert.Equal(0, snapshot.Ships[1].HeadingDegrees);
        Assert.Equal(7.5, snapshot.Ships[1].Speed);
        var rejected = Assert.Single(snapshot.Events, e => e.Kind == BattleEventKind.OrderRejected);
        Assert.Equal(start.OrderId, rejected.OrderId);
        Assert.Equal(start.PlayerId, rejected.PlayerId);
        Assert.Equal(start.ShipId, rejected.ShipId);
        Assert.Equal(OrderRejectionReason.AlreadyMoving, rejected.Reason);
        Assert.DoesNotContain(snapshot.Events, e => e.Kind == BattleEventKind.MovementStarted);
    }

    [Theory]
    [InlineData(120)]
    [InlineData(-120)]
    public void EndOfTickContactStopsUntilAnotherStart(int angle)
    {
        var ready = Ready();
        var state = new BattleState(ready with
        {
            Settings = ready.Settings with { SideInset = 3.5, ShipRadius = 1 },
            Ships = [ready.Ships[0] with { X = 3.5, Radius = 1 }, ready.Ships[1] with { X = 636.5, Radius = 1 }]
        });
        state.Orders.OpenTick(1);
        Submit(state, new StartMove());
        Submit(state, new Turn(angle));
        var first = state.Advance(1);
        Assert.Same(first, state.Advance(1));
        Assert.Equal(0, first.Ships[0].Speed);
        Assert.Equal(1, first.Ships[0].X);

        state.Orders.OpenTick(2);
        Submit(state, new Turn(-angle));
        Assert.Equal(first.Ships[0] with { HeadingDegrees = 0 }, state.Advance(2).Ships[0]);
    }

    [Theory]
    [InlineData(true, OrderRejectionReason.AlreadyMoving)]
    [InlineData(false, OrderRejectionReason.CommandRejected)]
    public void MovingShipUsesConfiguredStartRule(bool allow, OrderRejectionReason reason)
    {
        var calls = 0;
        var state = new BattleState(Ready(10), new GuardedStart(() => { calls++; return allow; }));
        state.Orders.OpenTick(1);
        var start = Submit(state, new StartMove());
        var result = state.Advance(1);
        Assert.Same(result, state.Advance(1));
        Assert.Equal(1, calls);
        Assert.Equal(new BattleEvent(BattleEventKind.OrderRejected, start.ShipId, start.PlayerId,
            start.OrderId, reason), result.Events[0]);
        Assert.Equal(state.InitialSnapshot.Ships[0] with { X = 81 }, result.Ships[0]);
    }

    private sealed class GuardedStart(Func<bool> allow) : MotionCommands
    {
        public override ICommand StartMove(IDrive target) =>
            new CompositeCommand(new Rule(allow), base.StartMove(target));
    }

    [Fact]
    public void InactiveShipsStayPutAndWallContactAllowsRestartInward()
    {
        var ready = WithSecondRow(Ready(50));
        var stopped = ready.Ships[2] with { IsActive = false };
        var state = new BattleState(ready with
        {
            Ships = [ready.Ships[0] with { X = 622 }, ready.Ships[1], stopped, ready.Ships[3]]
        });
        var contact = state.Advance(1);
        Assert.Equal(625, contact.Ships[0].X);
        Assert.Equal(0, contact.Ships[0].Speed);
        Assert.Equal(contact.Ships[0], state.Advance(2).Ships[0]);
        state.Orders.OpenTick(3);
        Submit(state, new StartMove());
        Submit(state, new Turn(180));
        var next = state.Advance(3);
        Assert.Equal(620, next.Ships[0].X);
        Assert.Equal(50, next.Ships[0].Speed);
        Assert.Equal(stopped, next.Ships[2]);
    }

    [Fact]
    public void OnlyTheLatestCompletedStepCanRepeatAndItDoesNotConsumeNewInput()
    {
        var calls = 0;
        var state = new BattleState(Ready(10), new DecoratedMotion(_ => { calls++; return true; }));
        Assert.Throws<InvalidOperationException>(() => state.Advance(0));
        state.Orders.OpenTick(1);
        Submit(state, new Turn(90));
        Assert.Throws<InvalidOperationException>(() => state.Advance(2));
        var batch = state.Orders.CloseTick(1);
        var first = state.Advance(1);
        Assert.Same(batch, state.Orders.CloseTick(1));
        Assert.Equal(241, first.Ships[0].Y);
        state.Orders.OpenTick(2);
        Submit(state, new Turn(-90));
        Assert.Same(first, state.Advance(1));
        Assert.Equal(2, calls);
        var second = state.Advance(2);
        Assert.Equal(81, second.Ships[0].X);
        Assert.Equal(241, second.Ships[0].Y);
        Assert.Equal(4, calls);
        Assert.Throws<InvalidOperationException>(() => state.Advance(1));
        Assert.Throws<InvalidOperationException>(() => state.Advance(4));
        Assert.Same(second, state.CurrentSnapshot);
        Assert.Equal(4, calls);
    }

    [Fact]
    public void FinalStepCanBeReadAgainButNeverExceeded()
    {
        var state = new BattleState(Ready());
        for (var tick = 1; tick <= 1200; tick++)
            Assert.Equal(tick, state.Advance(tick).Tick);
        var last = state.CurrentSnapshot;
        Assert.Throws<InvalidOperationException>(() => state.Advance(1201));
        Assert.Same(last, state.Advance(1200));
    }

    [Fact]
    public void RejectedReceiptIsReportedOnceBeforeSuccessfulFire()
    {
        var state = new BattleState(Ready());
        state.Orders.OpenTick(1);
        var fire = Submit(state, new Fire());
        var invalid = fire with { OrderId = Guid.NewGuid(), Action = new Turn(0) };
        var sink = state.Orders.Bind(fire.PlayerId);
        var denied = sink.Submit(invalid);
        Assert.Same(denied, sink.Submit(invalid));
        var first = state.Advance(1);
        Assert.Equal(new[]
        {
            new BattleEvent(BattleEventKind.OrderRejected, invalid.ShipId, invalid.PlayerId, invalid.OrderId,
                OrderRejectionReason.InvalidTurn),
            new BattleEvent(BattleEventKind.ShipFired, fire.ShipId, fire.PlayerId, fire.OrderId),
            new BattleEvent(BattleEventKind.ObjectsMoved),
            new BattleEvent(BattleEventKind.BattleContinues)
        }, first.Events);
        Assert.Equal(state.Ready.Ships.AsSpan(), first.Ships.AsSpan());
        Assert.NotEqual(first, first with { Events = [] });
        Assert.Same(first, state.Advance(1));
        Assert.Equal(new[] { BattleEventKind.ObjectsMoved, BattleEventKind.BattleContinues },
            state.Advance(2).Events.Select(e => e.Kind));
    }

    [Fact]
    public void RejectedFirstDisplacementRollsBackStartAndKeepsIndependentTurn()
    {
        var ready = Ready();
        var state = new BattleState(ready, new DecoratedMotion(target =>
        {
            target.X = 42;
            target.Speed = 99;
            return false;
        }));
        state.Orders.OpenTick(1);
        Submit(state, new Turn(45));
        var start = Submit(state, new StartMove());
        var snapshot = state.Advance(1);
        Assert.Equal(ready.Ships[0] with { HeadingDegrees = 45 }, snapshot.Ships[0]);
        Assert.Equal(new[]
        {
            BattleEventKind.ShipTurned,
            BattleEventKind.OrderRejected,
            BattleEventKind.ObjectsMoved,
            BattleEventKind.BattleContinues
        }, snapshot.Events.Select(e => e.Kind));
        Assert.Equal(start.OrderId, snapshot.Events[1].OrderId);
        Assert.Equal(OrderRejectionReason.CommandRejected, snapshot.Events[1].Reason);
        Assert.Equal(snapshot.Ships[0], state.Advance(2).Ships[0]);
    }

    [Fact]
    public void RejectedContinuousMovementDoesNotAffectOtherShipsOrBattles()
    {
        var ready = Ready(10);
        var state = new BattleState(ready, new DecoratedMotion(target => target.X > 100));
        var snapshot = state.Advance(1);
        Assert.Equal(ready.Ships[0], snapshot.Ships[0]);
        Assert.Equal(559, snapshot.Ships[1].X);
        Assert.Equal(BattleEventKind.MovementRejected, snapshot.Events[0].Kind);
        Assert.Equal(81, new BattleState(ready).Advance(1).Ships[0].X);
    }

    [Fact]
    public void RejectedStartDiscardsTheSpeedChangeBeforeMovement()
    {
        var state = new BattleState(Ready(), new DenyStart());
        state.Orders.OpenTick(1);
        var start = Submit(state, new StartMove());
        var result = state.Advance(1);
        Assert.Equal(state.InitialSnapshot.Ships.AsSpan(), result.Ships.AsSpan());
        Assert.Equal(new[]
        {
            new BattleEvent(BattleEventKind.OrderRejected, start.ShipId, start.PlayerId, start.OrderId,
                OrderRejectionReason.CommandRejected),
            new BattleEvent(BattleEventKind.ObjectsMoved),
            new BattleEvent(BattleEventKind.BattleContinues)
        }, result.Events);
        Assert.Equal(result.Ships.AsSpan(), state.Advance(2).Ships.AsSpan());
    }

    [Fact]
    public void RejectedTurnDiscardsItsDraftAndStopsTheSequence()
    {
        var state = new BattleState(Ready(), new DenyTurn());
        state.Orders.OpenTick(1);
        Submit(state, new Turn(30));
        Submit(state, new StartMove());
        var result = state.Advance(1);
        Assert.Equal(0, result.Ships[0].HeadingDegrees);
        Assert.Equal(85, result.Ships[0].X);
        Assert.Equal(BattleEventKind.OrderRejected, result.Events[0].Kind);
        Assert.Equal(OrderRejectionReason.CommandRejected, result.Events[0].Reason);
    }

    [Fact]
    public void ExceptionAfterOneShipMovedPreservesTheLastCommittedStepAndClosesIntake()
    {
        var calls = 0;
        var state = new BattleState(Ready(10), new DecoratedMotion(_ =>
            ++calls == 4 ? throw new ApplicationException() : true));
        var first = state.Advance(1);
        state.Orders.OpenTick(2);
        var turn = Submit(state, new Turn(90));
        Assert.Throws<ApplicationException>(() => state.Advance(2));
        Assert.Same(first, state.CurrentSnapshot);
        Assert.Equal(first.Ships.AsSpan(), state.Ships.AsSpan());
        Assert.Equal(OrderStatus.Closed, state.Orders.Bind(turn.PlayerId).Submit(turn).Status);
        Assert.Throws<InvalidOperationException>(() => state.Advance(2));
        Assert.Equal(4, calls);
    }

    [Fact]
    public void CommandCannotReenterTheStepOrCloseItsInbox()
    {
        BattleState state = null!;
        state = new BattleState(Ready(10), new DecoratedMotion(_ =>
        {
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => state.Advance(1)).Message);
            Assert.Throws<InvalidOperationException>(() => state.Orders.Close());
            Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
            return true;
        }));
        Assert.Equal(1, state.Advance(1).Tick);
    }

    [Fact]
    public void SpeedChangeStartsANewRunAndWallTimeIsLocalToTheLastStep()
    {
        var target = new ShipMotionAdapter(Ready(10).Ships[0]) { X = 100, Y = 100 };
        var move = new MoveCommand(target, 106 + target.Radius, 300, BattleState.TickSeconds);
        Assert.True(move.Execute());
        Assert.Equal(101, target.X);
        target.Speed = 20;
        Assert.True(move.Execute());
        Assert.Equal(103, target.X);
        Assert.True(move.Execute());
        Assert.Equal(105, target.X);
        Assert.True(move.Execute());
        Assert.Equal(106, target.X);
        Assert.Equal(0.5, target.EndFraction);
        Assert.Equal(0, target.Speed);
    }

    [Fact]
    public void FiniteStepsReachTheWallEvenWhenTheirTotalDistanceOverflows()
    {
        var target = new ShipMotionAdapter(Ready(double.MaxValue).Ships[0]);
        var move = new MoveCommand(target, double.MaxValue, 600, 0.6);
        Assert.True(move.Execute());
        Assert.True(move.Execute());
        Assert.Equal(double.MaxValue, target.X);
        Assert.Equal(240, target.Y);
        Assert.Equal(2d / 3, target.EndFraction, 12);
        Assert.Equal(0, target.Speed);
    }

    [Fact]
    public void CommandsValidateTheirOwnPreconditions()
    {
        var target = new ShipMotionAdapter(Ready(1).Ships[0]);
        Assert.False(new StartMoveCommand(target).Execute());
        Assert.Equal(1, target.Speed);
        foreach (var angle in new[] { -181, 0, 181 })
            Assert.False(new TurnCommand(target, angle).Execute());
        Assert.Equal(0, target.HeadingDegrees);
        target.HeadingDegrees = double.NaN;
        Assert.False(new TurnCommand(target, 1).Execute());
        Assert.True(double.IsNaN(target.HeadingDegrees));
    }

    private sealed class Rule(Func<bool> apply) : ICommand
    {
        public bool Execute() => apply();
    }

    private sealed class DecoratedMotion(Func<IMovable, bool> rule) : MotionCommands
    {
        public override ICommand Move(IMovable target, BattleWorldSettings field) =>
            new CompositeCommand(base.Move(target, field), new Rule(() => rule(target)));
    }

    private sealed class DenyStart : MotionCommands
    {
        public override ICommand StartMove(IDrive target) =>
            new CompositeCommand(base.StartMove(target), new Rule(() =>
            {
                Assert.Equal(50, target.Speed);
                return false;
            }));
    }

    private sealed class DenyTurn : MotionCommands
    {
        public override ICommand Turn(IRotatable target, int deltaDegrees) =>
            new CompositeCommand(base.Turn(target, deltaDegrees), new Rule(() => false),
                new Rule(() => throw new InvalidOperationException()));
    }
}
