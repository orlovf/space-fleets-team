using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class MissileTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void PersonalMagazineIsIndependentOfFuelAndReplaysThroughVictory(bool missiles, bool fuel)
    {
        var profile = (missiles, fuel) switch
        {
            (true, true) => LocalBattleSetup.FuelMissiles,
            (true, false) => LocalBattleSetup.Missiles,
            (false, true) => LocalBattleSetup.Fuel,
            _ => LocalBattleSetup.Basic
        };
        if (missiles)
            Assert.Equal(new RuleProfileKey(fuel ? "extended-fuel-missiles" : "extended-missiles", 1), profile.Key);
        var clock = new BattleFlow();
        var service = new MatchmakingService(clock, LocalBattleSetup.Profiles);
        var first = clock.NewRequest(1) with { AcceptedProfiles = [profile.Key] };
        var second = clock.NewRequest(2) with { AcceptedProfiles = [profile.Key] };
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(first));
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(second));
        var group = Assert.IsType<GroupSnapshot>(service.TryMatch(clock));
        Assert.Equal(profile, group.SelectedProfile);
        Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, first.PlayerId)));
        Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, second.PlayerId)));
        var id = Assert.IsType<BattleId>(service.GetGroup(group.GroupId)!.BattleId);
        var options = new BattleSetupOptions(ShipsPerFleet: 2);
        var initializer = new BattleInitializer(clock, service, options);
        Assert.Equal(BattleDeliveryStatus.Delivered, service.DeliverBattle(id, initializer).Status);
        Assert.Equal(ConnectionResult.Connected, initializer.Connect(id, first.PlayerId));
        Assert.Equal(ConnectionResult.Started, initializer.Connect(id, second.PlayerId));

        var packets = new List<ImmutableArray<ShipOrder>>();
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [first.Bot] = () => new Gunner(packets),
            [second.Bot] = () => new LocalTestBot()
        });
        var host = new BattleHost(initializer, LocalBattleSetup.CreateFactory(bots), service.Terminate, clock);
        Assert.True(host.PrepareAndStart(id));
        var initial = Assert.IsType<BattleSnapshot>(host.GetSnapshot(id));
        var battle = Assert.IsType<BattleCreated>(service.GetBattle(id));
        var replay = BattleState.ForReplay(BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options)), clock);
        Assert.Equal(initial, replay.InitialSnapshot);

        // The second ship fires at tick 11, so its shot reaches the last target on tick 38.
        for (var tick = 1; tick <= 38; tick++)
        {
            var snapshot = host.Advance(id, tick);
            Assert.Same(snapshot, host.Advance(id, tick));
            Assert.Equal(tick, packets.Count);
            replay.Orders.OpenTick(tick);
            replay.Orders.Bind(first.PlayerId).SubmitBatch(packets[tick - 1]);
            Assert.Equal(snapshot, replay.Advance(tick));
            var shooter = snapshot.Ships[0];
            Assert.Equal(missiles ? Math.Max(0, 10 - tick) : (int?)null, shooter.Missiles);
            Assert.Equal(missiles ? (tick < 11 ? 10 : 9) : (int?)null, snapshot.Ships[1].Missiles);
            Assert.Equal(missiles ? 10 : (int?)null, snapshot.Ships[2].Missiles);
            if (tick <= 10)
            {
                Assert.Equal(tick, snapshot.Rockets.Length);
                Assert.Single(snapshot.Events, e => e.Kind == BattleEventKind.ShipFired && e.ShipId == shooter.Id);
            }
            if (tick == 11)
            {
                Assert.Equal(155, shooter.X);
                Assert.Equal(fuel ? 99 : (int?)null, shooter.Fuel);
                Assert.Equal(missiles ? 11 : 12, snapshot.Rockets.Length);
                var fire = packets[10][0];
                var outcome = Assert.Single(snapshot.Events, e => e.OrderId == fire.OrderId);
                Assert.Equal(missiles ? BattleEventKind.OrderRejected : BattleEventKind.ShipFired, outcome.Kind);
                Assert.Equal(missiles ? OrderRejectionReason.NoMissiles : (OrderRejectionReason?)null, outcome.Reason);
            }
        }
        Assert.All(initial.Ships, ship => Assert.Equal(missiles ? 10 : (int?)null, ship.Missiles));
        Assert.Equal(BattleResultReason.Elimination, replay.Result!.Reason);
        Assert.Equal(profile.Key, replay.Result.Profile);
    }

    [Fact]
    public void EmptyTankCancelsStartWithoutRestoringTheMissile()
    {
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = LocalBattleSetup.FuelMissiles };
        var options = new BattleSetupOptions(Width: 668, ShipsPerFleet: 1, InitialSpeed: 50);
        var state = BattleState.ForReplay(BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options)));
        for (var tick = 1; tick <= 100; tick++)
            state.Advance(tick);
        var ship = state.CurrentSnapshot.Ships[0];
        Assert.Equal(0, ship.Fuel);
        Assert.Equal(0, ship.Speed);
        state.Orders.OpenTick(101);
        var start = Order(new StartMove());
        var shot = Order(new Fire());
        var sink = state.Orders.Bind(ship.PlayerId);
        Assert.All(sink.SubmitBatch([shot, start, Order(new Turn(180))]), r => Assert.Equal(OrderStatus.Accepted, r.Status));
        var result = state.Advance(101);
        Assert.Equal(ship with { HeadingDegrees = 180, Missiles = 9 }, result.Ships[0]);
        Assert.Equal(180, Assert.Single(result.Rockets).HeadingDegrees);
        Assert.Single(result.Events, e => e.Kind == BattleEventKind.ShipFired && e.OrderId == shot.OrderId);
        Assert.Single(result.Events, e => e.Kind == BattleEventKind.OrderRejected &&
            e.OrderId == start.OrderId && e.Reason == OrderRejectionReason.InsufficientFuel);

        ShipOrder Order(ShipAction action) =>
            new(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id, Guid.NewGuid(), 101, action);
    }

    private sealed class Gunner(List<ImmutableArray<ShipOrder>> packets) : IScenarioBot
    {
        private BotContext context = null!;
        public void Bind(BotContext binding) => context = binding;
        public void Dispose() { }

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            ShipOrder Order(int number, ShipAction action) => new(context.BattleId, context.PlayerId,
                context.FleetId, new ShipId(context.FleetId, number), Guid.NewGuid(), tick, action);
            ImmutableArray<ShipOrder> orders = tick switch
            {
                <= 10 => [Order(1, new Fire())],
                11 => [Order(1, new Fire()), Order(1, new StartMove()), Order(2, new Fire())],
                _ => []
            };
            packets.Add(orders);
            return orders;
        }
    }
}
