using System;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class MotionPrecisionTests
{
    private static BattleState Create(BattleSetupOptions options, MotionCommands? commands = null)
    {
        var flow = new BattleFlow();
        var world = BattleWorld.Create(flow.CreateBattle(limited: false), options);
        return new BattleState(BattleReadyMapper.FromWorld(world), commands, flow);
    }

    private static void Send(BattleState state, int side, ShipAction action)
    {
        var ship = state.Ready.Ships[side];
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), state.CurrentSnapshot.Tick + 1, action);
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(order).Status);
    }

    [Theory]
    [InlineData(-1e-8, false)]
    [InlineData(-1e-8, true)]
    [InlineData(0, false)]
    [InlineData(0, true)]
    [InlineData(1e-8, false)]
    [InlineData(1e-8, true)]
    public void LastTickDistinguishesContactFromMissAfterLongApproach(double margin, bool bothFire)
    {
        var state = Create(new BattleSetupOptions(Width: 1309 + margin, ShipsPerFleet: 1, InitialSpeed: 1, Seed: 42));
        for (var tick = 1; tick < 1200; tick++)
        {
            if (tick == 1171)
            {
                state.Orders.OpenTick(tick);
                Send(state, 0, new Fire());
                if (bothFire)
                    Send(state, 1, new Fire());
            }
            Assert.Null(state.Advance(tick).Result);
        }

        // At t = 1 the rocket reaches 150 + 117 + 750, the target reaches 1039 + margin.
        var last = state.Advance(1200);
        var reason = margin > 0 ? BattleResultReason.TickLimit :
            bothFire ? BattleResultReason.MutualDestruction : BattleResultReason.Elimination;
        Assert.Equal(reason, last.Result!.Reason);
        Assert.Equal(margin > 0, last.Ships[1].IsActive);
        Assert.Equal(margin > 0 || !bothFire, last.Ships[0].IsActive);
        var losses = last.Events.Where(e => e.Kind == BattleEventKind.ObjectsDestroyed).ToArray();
        Assert.Equal(margin > 0 ? 0 : bothFire ? 4 : 2, losses.Length);
        // Relative speed is 25.1 units per tick, including the target's approach.
        Assert.All(losses, e => Assert.Equal(1 + margin / 25.1, e.ContactFraction!.Value, 12));
        Assert.Same(last, state.Advance(1200));
    }

    [Fact]
    public void MovingTargetIsHitOnStepThirtyWithoutAnExtraTurn()
    {
        var state = Create(new BattleSetupOptions(Width: 1084, ShipsPerFleet: 1, InitialSpeed: 4));
        state.Orders.OpenTick(1);
        Send(state, 0, new Fire());
        for (var tick = 1; tick < 30; tick++)
            Assert.Null(state.Advance(tick).Result);

        var last = state.Advance(30);
        Assert.Equal(BattleResultReason.Elimination, last.Result?.Reason);
        Assert.Equal(922, last.Ships[1].X);
        Assert.Equal(1, Assert.Single(last.RocketPaths).EndFraction);
        Assert.Throws<InvalidOperationException>(() => state.Advance(31));
    }

    [Theory]
    [InlineData(22, 4, 5, 20)]
    [InlineData(150, 83, 100, 980)]
    public void TurningAfterExactWallContactDoesNotRestartTheDrive(double inset, double speed, int tick, double wall)
    {
        var state = Create(new BattleSetupOptions(ShipsPerFleet: 1, SideInset: inset, InitialSpeed: speed));
        if (wall < inset)
        {
            state.Orders.OpenTick(1);
            Send(state, 0, new Turn(180));
        }
        for (var i = 1; i < tick; i++)
            Assert.Equal(speed, state.Advance(i).Ships[0].Speed);

        var stopped = state.Advance(tick).Ships[0];
        state.Orders.OpenTick(tick + 1);
        Send(state, 0, new Turn(-180));
        var turned = state.Advance(tick + 1).Ships[0];
        Assert.Equal(0, stopped.Speed);
        Assert.Equal(wall, stopped.X);
        Assert.Equal(0, turned.Speed);
        Assert.Equal(wall, turned.X);
        Assert.NotEqual(stopped.HeadingDegrees, turned.HeadingDegrees);

        state.Orders.OpenTick(tick + 2);
        Send(state, 0, new StartMove());
        Assert.Equal(wall < inset ? 25 : 975, state.Advance(tick + 2).Ships[0].X);
    }

    [Theory]
    [InlineData(1000 + 1e-8, 83, 100)]
    [InlineData(1000 + 1d / (1L << 40), 83, 100)]
    [InlineData(10_000_170 + 1e-8, 100_000, 1000)]
    public void JustShortOfWallKeepsSpeedAndTurnsWithoutRestart(double width, double speed, int lastTick)
    {
        var state = Create(new BattleSetupOptions(Width: width, Height: 30_000, ShipsPerFleet: 1, InitialSpeed: speed));
        for (var tick = 1; tick < lastTick; tick++)
            state.Advance(tick);
        var before = state.Advance(lastTick).Ships[0];
        Assert.Equal(speed, before.Speed);
        Assert.True(before.X < state.Ready.Settings.Width - before.Radius);
        state.Orders.OpenTick(lastTick + 1);
        Send(state, 0, new Turn(90));
        var after = state.Advance(lastTick + 1).Ships[0];
        Assert.Equal(before.X, after.X);
        Assert.Equal(before.Y + speed / 10, after.Y);
    }

    [Fact]
    public void RejectedCompositeDoesNotAdvanceTheStraightRun()
    {
        var state = Create(new BattleSetupOptions(ShipsPerFleet: 1, InitialSpeed: 4), new PauseOnce());
        state.Advance(1);
        var before = state.Advance(2);
        var paused = state.Advance(3);
        Assert.Equal(before.Ships[0], paused.Ships[0]);
        Assert.Contains(paused.Events, e => e.Kind == BattleEventKind.MovementRejected);
        Assert.Same(paused, state.Advance(3));
        Assert.Equal(151.2, state.Advance(4).Ships[0].X, 12);
    }

    private sealed class PauseOnce : MotionCommands
    {
        private int moves;

        public override ICommand Move(IMovable target, BattleWorldSettings field)
        {
            var move = base.Move(target, field);
            return target.HeadingDegrees == 0 && ++moves == 3 ? new CompositeCommand(move, new Reject()) : move;
        }
    }

    private sealed class Reject : ICommand
    {
        public bool Execute() => false;
    }
}
