using System;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class CollisionTests
{
    [Theory]
    [InlineData(-1d / (1 << 23))]
    [InlineData(0)]
    [InlineData(1d / (1L << 40))]
    [InlineData(1d / (1 << 25))]
    [InlineData(1d / (1 << 23))]
    [InlineData(1d / (1 << 21))]
    public void LastStepGrazingRequiresTheClosestPointToBeInRange(double gap)
    {
        var flow = new BattleFlow();
        var options = new BattleSetupOptions(Width: 7519 + gap, Height: 18, ShipsPerFleet: 2,
            ShipRadius: 1, InitialSpeed: 30);
        var world = BattleWorld.Create(flow.CreateBattle(limited: false), options);
        var state = new BattleState(BattleReadyMapper.FromWorld(world), timeProvider: flow);
        var ship = world.Ships[0];
        for (var tick = 1; tick < 1200; tick++)
        {
            if (tick <= 2)
            {
                state.Orders.OpenTick(tick);
                var order = new ShipOrder(world.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
                    Guid.NewGuid(), tick, new Turn(tick == 1 ? 90 : -90));
                Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(order).Status);
            }
            Assert.Null(state.Advance(tick).Result);
        }

        state.Orders.OpenTick(1200);
        Assert.Equal(OrderStatus.Accepted, SubmitFire(state, 0, 1200).Status);
        var last = state.Advance(1200);
        // Both targets are exactly three units off the line. Relative travel is 25 + 3.
        AssertTerminal(state, last, gap > 0 ? BattleResultReason.TickLimit : BattleResultReason.Elimination,
            gap > 0 ? null : ship.Id.FleetId);
        Assert.All(last.Ships.Skip(2), target => Assert.Equal(gap > 0, target.IsActive));
        var losses = last.Events.Where(e => e.Kind == BattleEventKind.ObjectsDestroyed).ToArray();
        Assert.Equal(gap > 0 ? 0 : 3, losses.Length);
        // The launch position after 1198 horizontal steps can differ by one coordinate ULP.
        Assert.All(losses, e => Assert.Equal(1 + gap / 28, e.ContactFraction!.Value, 12));
    }

    [Theory]
    [InlineData(200)]
    [InlineData(2e15)]
    public void VerticalMissIsIndependentOfFieldHeight(double height)
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var options = new BattleSetupOptions(Width: 100, Height: height, ShipsPerFleet: 1,
            SideInset: 48.25, ShipRadius: 1);
        var world = BattleWorld.Create(battle, options);
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        var ship = world.Ships[0];
        state.Orders.OpenTick(1);
        var turn = new ShipOrder(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), 1, new Turn(90));
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(turn).Status);
        Assert.Equal(OrderStatus.Accepted, SubmitFire(state, 0, 1).Status);

        // The horizontal separation alone exceeds both radii combined.
        var step = state.Advance(1);
        Assert.True(step.Ships[1].IsActive);
        Assert.Equal(ship.Y + 25, Assert.Single(step.Rockets).Y);
        Assert.DoesNotContain(step.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
    }

    [Fact]
    public void DiagonalShotHitsTheSecondEnemyBeforeItCanReachTheWall()
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var options = new BattleSetupOptions(Width: 150 + 400 / Math.Sqrt(2));
        var world = BattleWorld.Create(battle, options);
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        state.Orders.OpenTick(1);
        var ship = world.Ships[0];
        var turn = new ShipOrder(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), 1, new Turn(45));
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(turn).Status);
        Assert.Equal(OrderStatus.Accepted, SubmitFire(state, 0, 1).Status);
        for (var tick = 1; tick <= 7; tick++)
            Assert.Single(state.Advance(tick).Rockets);
        var hit = state.Advance(8);
        Assert.Empty(hit.Rockets);
        Assert.False(Assert.Single(hit.RocketPaths).Exited);
        Assert.Equal(world.Ships[4].Id, Assert.Single(hit.Ships, s => !s.IsActive).Id);
        Assert.Equal(BattleStatus.Active, hit.Status);
        Assert.Null(hit.Result);
        Assert.Equal(BattleEventKind.BattleContinues, hit.Events[^1].Kind);

        state.Orders.OpenTick(9);
        var denied = SubmitFire(state, 4, 9);
        Assert.Equal(OrderStatus.Rejected, denied.Status);
        Assert.Equal(OrderRejectionReason.InactiveShip, denied.Reason);
        var next = state.Advance(9);
        Assert.Empty(next.Rockets);
        Assert.DoesNotContain(next.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
        Assert.Equal(BattleEventKind.BattleContinues, next.Events[^1].Kind);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
    [InlineData(1172, false)]
    [InlineData(1172, true)]
    [InlineData(1173, false)]
    [InlineData(1173, true)]
    public void MirroredShipsAreHitOnTheTwentyEighthFlightStep(int launchTick, bool bothFire)
    {
        using var session = Start();
        var state = Launch(session, launchTick, bothFire);
        var hitTick = launchTick + 27;
        while (state.CurrentSnapshot.Tick < hitTick - 1)
            state.Advance(state.CurrentSnapshot.Tick + 1);
        var before = state.CurrentSnapshot;
        Assert.Equal(BattleStatus.Active, before.Status);
        Assert.Null(before.Result);
        Assert.Equal(BattleEventKind.BattleContinues, before.Events[^1].Kind);
        Assert.All(before.Ships, ship => Assert.True(ship.IsActive));
        Assert.Equal(825, before.Rockets[0].X);
        if (bothFire)
            Assert.Equal(175, before.Rockets[1].X);

        var hit = state.Advance(hitTick);
        Assert.Equal(hitTick, hit.Tick);
        Assert.Empty(hit.Rockets);
        Assert.Equal(!bothFire, hit.Ships[0].IsActive);
        Assert.False(hit.Ships[1].IsActive);
        Assert.Equal(BattleEventKind.ObjectsMoved, hit.Events[0].Kind);
        var losses = hit.Events.Skip(1).SkipLast(2).ToArray();
        Assert.Equal(bothFire ? 4 : 2, losses.Length);
        Assert.All(losses, loss =>
        {
            Assert.Equal(BattleEventKind.ObjectsDestroyed, loss.Kind);
            Assert.Equal(DestructionCause.RocketImpact, loss.Cause);
            Assert.Equal(0.12, Assert.IsType<double>(loss.ContactFraction), 10);
        });
        foreach (var rocket in before.Rockets)
            Assert.Single(losses, loss => loss.RocketId == rocket.Id);
        foreach (var ship in hit.Ships.Where(ship => !ship.IsActive))
            Assert.Single(losses, loss => loss.ShipId == ship.Id);

        AssertTerminal(state, hit, bothFire ? BattleResultReason.MutualDestruction : BattleResultReason.Elimination,
            bothFire ? null : before.Ships[0].Id.FleetId);
        Assert.All(before.Ships, ship => Assert.True(ship.IsActive));
        Assert.Null(before.Result);
    }

    [Fact]
    public void LaunchOneTickLaterLeavesThreeUnitsBeforeContactAtTheLimit()
    {
        using var session = Start();
        var state = Launch(session, 1174, false);
        for (var tick = 1174; tick <= 1199; tick++)
            state.Advance(tick);
        Assert.Equal(BattleStatus.Active, state.CurrentSnapshot.Status);
        Assert.Equal(BattleEventKind.BattleContinues, state.CurrentSnapshot.Events[^1].Kind);
        Assert.Null(state.Result);
        var last = state.Advance(1200);
        Assert.Equal(1200, last.Tick);
        AssertTerminal(state, last, BattleResultReason.TickLimit, null);
        Assert.Equal(825, Assert.Single(last.Rockets).X);
        Assert.All(last.Ships, ship => Assert.True(ship.IsActive));
        Assert.DoesNotContain(last.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
    }

    private static void AssertTerminal(BattleState state, BattleSnapshot last, BattleResultReason reason, FleetId? winner)
    {
        Assert.Equal(BattleStatus.Finished, last.Status);
        var result = Assert.IsType<BattleResult>(last.Result);
        Assert.Equal(last.Tick, result.FinalTick);
        Assert.Equal(winner.HasValue ? BattleOutcome.Victory : BattleOutcome.Draw, result.Outcome);
        Assert.Equal(reason, result.Reason);
        Assert.Equal(winner, result.WinnerFleetId);
        Assert.Equal(winner.HasValue ? BattleEventKind.WinnerDetermined : BattleEventKind.Draw, last.Events[^2].Kind);
        Assert.Equal(winner, last.Events[^2].WinnerFleetId);
        Assert.Equal(BattleEventKind.BattleEnded, last.Events[^1].Kind);
        Assert.DoesNotContain(last.Events, e => e.Kind == BattleEventKind.BattleContinues);

        Assert.Same(last, state.Advance(last.Tick));
        Assert.Throws<InvalidOperationException>(() => state.Orders.OpenTick(last.Tick + 1));
        Assert.Equal(OrderStatus.Closed, SubmitFire(state, 0, last.Tick + 1).Status);
        Assert.Throws<InvalidOperationException>(() => state.Advance(last.Tick + 1));
        Assert.Same(last, state.CurrentSnapshot);
        Assert.Same(result, state.Result);
    }

    private static BattleState Launch(BattleSession session, int tick, bool bothFire)
    {
        var state = new BattleState(BattleReadyMapper.FromWorld(session.World));
        Assert.Equal(150, state.InitialSnapshot.Ships[0].X);
        Assert.Equal(850, state.InitialSnapshot.Ships[1].X);
        for (var i = 1; i < tick; i++)
            state.Advance(i);
        state.Orders.OpenTick(tick);
        if (bothFire)
            Assert.Equal(OrderStatus.Accepted, SubmitFire(state, 1, tick).Status);
        Assert.Equal(OrderStatus.Accepted, SubmitFire(state, 0, tick).Status);
        return state;
    }

    private static OrderReceipt SubmitFire(BattleState state, int index, int tick)
    {
        var ship = state.CurrentSnapshot.Ships[index];
        return state.Orders.Bind(ship.PlayerId).Submit(new ShipOrder(state.CurrentSnapshot.BattleId,
            ship.PlayerId, ship.Id.FleetId, ship.Id, Guid.NewGuid(), tick, new Fire()));
    }

    private static BattleSession Start()
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(ShipsPerFleet: 1);
        var battle = flow.CreateBattle(limited: false);
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var receiver = new Receiver();
        Assert.True(flow.Initializer.PrepareAndStart(battle.BattleId, flow.Factory, receiver));
        return Assert.IsType<BattleSession>(receiver.Session);
    }

    private sealed class Receiver : IBattleStarter
    {
        internal BattleSession? Session { get; private set; }
        public bool Start(BattleSession session) { Session = session; return true; }
    }
}
