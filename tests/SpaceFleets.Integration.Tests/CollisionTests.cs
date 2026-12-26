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
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(1, true)]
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
        Assert.All(before.Ships, ship => Assert.True(ship.IsActive));
        Assert.Equal(825, before.Rockets[0].X);
        if (bothFire)
            Assert.Equal(175, before.Rockets[1].X);

        var hit = state.Advance(hitTick);
        Assert.Same(hit, state.Advance(hitTick));
        Assert.Empty(hit.Rockets);
        Assert.Equal(!bothFire, hit.Ships[0].IsActive);
        Assert.False(hit.Ships[1].IsActive);
        Assert.Equal(BattleEventKind.ObjectsMoved, hit.Events[0].Kind);
        var losses = hit.Events.Skip(1).ToArray();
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

        if (hitTick == 28)
        {
            state.Orders.OpenTick(29);
            var denied = SubmitFire(state, 1, 29);
            Assert.Equal(OrderStatus.Rejected, denied.Status);
            Assert.Equal(OrderRejectionReason.InactiveShip, denied.Reason);
            var next = state.Advance(29);
            Assert.Empty(next.Rockets);
            Assert.DoesNotContain(next.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
        }
    }

    [Fact]
    public void LaunchOneTickLaterLeavesThreeUnitsBeforeContactAtTheLimit()
    {
        using var session = Start();
        var state = Launch(session, 1174, false);
        for (var tick = 1174; tick <= 1200; tick++)
            state.Advance(tick);
        var last = state.CurrentSnapshot;
        Assert.Same(last, state.Advance(1200));
        Assert.Equal(825, Assert.Single(last.Rockets).X);
        Assert.All(last.Ships, ship => Assert.True(ship.IsActive));
        Assert.DoesNotContain(last.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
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
