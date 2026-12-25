using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class BattleReadyTests
{
    [Fact]
    public void MissingWorldIsRejected() =>
        Assert.Throws<System.ArgumentNullException>(() => BattleReadyMapper.FromWorld(null!));

    [Theory]
    [InlineData(false, null)]
    [InlineData(true, 5)]
    public void PreparedWorldSurvivesHandoffAndCleanupAtTickZero(bool limited, int? expectedFuel)
    {
        var flow = new BattleFlow();
        var options = new BattleSetupOptions(Width: 843.5, Height: 499, ShipsPerFleet: 2,
            SideInset: 77.25, InitialSpeed: 12.5, ShipRadius: 16.75, Seed: -71);
        flow.Initializer.SetupOptions = options;
        var battle = flow.CreateBattle(limited: limited);
        flow.Deliver(battle);
        // The registered world must keep the original settings even if the host changes its defaults.
        flow.Initializer.SetupOptions = new BattleSetupOptions();
        flow.ConnectBoth(battle);
        var receiver = new Receiver();
        Assert.True(flow.Initializer.PrepareAndStart(battle.BattleId, flow.Factory, receiver));
        var session = Assert.IsType<BattleSession>(receiver.Session);
        using (session)
        {
            Assert.True(session.OrdersOpen);
            Assert.Equal(BattlePhase.HandedOff, flow.Initializer.GetPhase(battle.BattleId));
        }
        Assert.False(session.OrdersOpen);
        Assert.All(flow.Bots, pair => Assert.Null(pair.Bot.Context));

        var ready = Assert.IsType<BattleReady>(receiver.Ready);
        Assert.Equal(battle, ready.Battle);
        Assert.Equal(0, ready.InitialTick);
        Assert.Equal(options.Width, ready.Settings.Width);
        Assert.Equal(options.Height, ready.Settings.Height);
        Assert.Equal(options.ShipsPerFleet, ready.Settings.ShipsPerFleet);
        Assert.Equal(options.Formation, ready.Settings.Formation);
        Assert.Equal(options.SideInset, ready.Settings.SideInset);
        Assert.Equal(options.InitialSpeed, ready.Settings.InitialSpeed);
        Assert.Equal(options.ShipRadius, ready.Settings.ShipRadius);
        Assert.Equal(options.Seed, ready.Settings.Seed);

        var snapshot = Assert.IsType<BattleState>(receiver.State).InitialSnapshot;
        Assert.Equal(battle.BattleId, snapshot.BattleId);
        Assert.Equal(0, snapshot.Tick);
        Assert.Equal(2 * options.ShipsPerFleet, ready.Ships.Length);
        Assert.Equal(ready.Ships.Length, snapshot.Ships.Length);
        for (var i = 0; i < ready.Ships.Length; i++)
        {
            var owner = battle.Participants[i / options.ShipsPerFleet];
            var ship = ready.Ships[i];
            Assert.Equal(new ShipId(owner.FleetId, i % options.ShipsPerFleet + 1), ship.Id);
            Assert.Equal(owner.PlayerId, ship.PlayerId);
            Assert.Equal(expectedFuel, ship.Fuel);
            Assert.Equal(ship, snapshot.Ships[i]);
        }
        Assert.Equal(new[] { "Created", "Bound", "World" }, flow.Stages);
        flow.AssertBusy(battle);
    }

    private sealed class Receiver : IBattleStarter
    {
        internal BattleSession? Session { get; private set; }
        internal BattleReady? Ready { get; private set; }
        internal BattleState? State { get; private set; }

        public bool Start(BattleSession session)
        {
            Assert.False(session.OrdersOpen);
            var ready = BattleReadyMapper.FromWorld(session.World);
            Assert.Equal(session.InitialTick, ready.InitialTick);
            Assert.Equal(session.World.Ships.Length, ready.Ships.Length);
            for (var i = 0; i < ready.Ships.Length; i++)
                Assert.Same(session.World.Ships[i], ready.Ships[i]);
            var state = new BattleState(ready);
            Assert.False(session.OrdersOpen);
            Assert.All(session.Bindings, binding =>
                Assert.Equal(OrderRejection.Closed, binding.Context.ProbeOrder(binding.Context.FleetId)));
            Ready = ready;
            State = state;
            Session = session;
            return true;
        }
    }
}
