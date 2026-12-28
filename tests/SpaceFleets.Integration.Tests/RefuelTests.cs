using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class RefuelTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MatchedBattleRefuelsFromThePreviousPositionAndReplaysThroughVictory(bool missiles)
    {
        var profile = missiles ? LocalBattleSetup.FuelMissilesRefuel : LocalBattleSetup.FuelRefuel;
        var key = new RuleProfileKey(missiles ? "extended-fuel-missiles-refuel" : "extended-fuel-refuel", 1);
        Assert.Equal(key, profile.Key);
        var clock = new BattleFlow();
        var service = new MatchmakingService(clock, LocalBattleSetup.Profiles);
        var first = clock.NewRequest(1) with { AcceptedProfiles = [key] };
        var second = clock.NewRequest(2) with { AcceptedProfiles = [key] };
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(first));
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(second));
        var group = Assert.IsType<GroupSnapshot>(service.TryMatch(clock));
        Assert.Equal(profile.Canonicalize(), group.SelectedProfile);
        Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, first.PlayerId)));
        Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, second.PlayerId)));
        var id = Assert.IsType<BattleId>(service.GetGroup(group.GroupId)!.BattleId);
        var options = new BattleSetupOptions(ShipsPerFleet: 1);
        var initializer = new BattleInitializer(clock, service, options);
        Assert.Equal(BattleDeliveryStatus.Delivered, service.DeliverBattle(id, initializer).Status);
        Assert.Equal(ConnectionResult.Connected, initializer.Connect(id, first.PlayerId));
        Assert.Equal(ConnectionResult.Started, initializer.Connect(id, second.PlayerId));
        var packets = new List<ImmutableArray<ShipOrder>>();
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [first.Bot] = () => new Pilot(packets),
            [second.Bot] = () => new LocalTestBot()
        });
        var host = new BattleHost(initializer, LocalBattleSetup.CreateFactory(bots), service.Terminate, clock);
        Assert.True(host.PrepareAndStart(id));
        var initial = Assert.IsType<BattleSnapshot>(host.GetSnapshot(id));
        var battle = Assert.IsType<BattleCreated>(service.GetBattle(id));
        var replay = BattleState.ForReplay(BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options)), clock);
        Assert.Equal(initial, replay.InitialSnapshot);

        // The shot launched at X=400 on tick 51 reaches the other ship after 18 steps.
        for (var tick = 1; tick <= 68; tick++)
        {
            var snapshot = host.Advance(id, tick);
            Assert.Same(snapshot, host.Advance(id, tick));
            Assert.Equal(tick, packets.Count);
            var packet = packets[tick - 1];
            replay.Orders.OpenTick(tick);
            var sink = replay.Orders.Bind(first.PlayerId);
            Assert.All(sink.SubmitBatch(packet), r => Assert.Equal(OrderStatus.Accepted, r.Status));
            Assert.Equal(snapshot, replay.Advance(tick));
            var ship = snapshot.Ships[0];
            Assert.Equal(missiles ? (tick < 51 ? 10 : 9) : (int?)null, ship.Missiles);
            Assert.Equal(tick <= 50 ? 300 : tick == 51 ? 270 : 249, snapshot.Tanker!.Stock);
            if (tick == 50)
            {
                Assert.Equal(400, ship.X);
                Assert.Equal(50, ship.Fuel);
                Assert.Single(snapshot.Events, e => e.OrderId == packet[0].OrderId &&
                    e.Kind == BattleEventKind.OrderRejected && e.Reason == OrderRejectionReason.OutOfRange);
            }
            if (tick is 51 or 52)
            {
                Assert.Equal(tick == 51 ? 405 : 410, ship.X);
                Assert.Equal(tick == 51 ? 79 : 99, ship.Fuel);
                var transfer = Assert.Single(snapshot.Events, e => e.Kind == BattleEventKind.ShipRefueled);
                Assert.Equal(packet[^1].OrderId, transfer.OrderId);
                Assert.Equal(ship.Id, transfer.ShipId);
                Assert.Equal(tick == 51 ? 30 : 21, transfer.FuelTransferred);
            }
        }
        Assert.Equal(300, initial.Tanker!.Stock);
        Assert.Equal(100, initial.Ships[0].Fuel);
        Assert.Equal(BattleResultReason.Elimination, replay.Result!.Reason);
        Assert.Equal(key, replay.Result.Profile);
    }

    [Fact]
    public void FourOrdersStartTheDriveAndUseTheRefillBeforeMovement()
    {
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = LocalBattleSetup.FuelMissilesRefuel };
        var options = new BattleSetupOptions(Width: 200, ShipsPerFleet: 1, SideInset: 40);
        var state = BattleState.ForReplay(BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options)));
        var ship = state.InitialSnapshot.Ships[0];
        var sink = state.Orders.Bind(ship.PlayerId);
        ShipOrder Order(int tick, ShipAction action) =>
            new(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id, Guid.NewGuid(), tick, action);

        state.Orders.OpenTick(1);
        sink.SubmitBatch([Order(1, new Turn(180)), Order(1, new StartMove())]);
        for (var tick = 1; tick <= 4; tick++)
            state.Advance(tick);
        Assert.Equal(ship with { X = 20, HeadingDegrees = 180, Fuel = 96 }, state.CurrentSnapshot.Ships[0]);
        state.Orders.OpenTick(5);
        var receipts = sink.SubmitBatch([Order(5, new Fire()), Order(5, new StartMove()),
            Order(5, new Refuel()), Order(5, new Turn(180))]);
        Assert.All(receipts, r => Assert.Equal(OrderStatus.Accepted, r.Status));
        var result = state.Advance(5);
        Assert.Equal(new[] { BattleEventKind.ShipTurned, BattleEventKind.ShipRefueled,
            BattleEventKind.MovementStarted, BattleEventKind.ShipFired },
            result.Events.Where(e => e.OrderId.HasValue).Select(e => e.Kind));
        Assert.Equal(ship with { X = 25, Speed = 50, Fuel = 99, Missiles = 9 }, result.Ships[0]);
        Assert.Equal(296, result.Tanker!.Stock);
        Assert.Equal(0, Assert.Single(result.Rockets).HeadingDegrees);
    }

    private sealed class Pilot(List<ImmutableArray<ShipOrder>> packets) : IScenarioBot
    {
        private BotContext context = null!;
        public void Bind(BotContext binding) => context = binding;
        public void Dispose() { }

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            ShipOrder Order(ShipAction action) => new(context.BattleId, context.PlayerId,
                context.FleetId, new ShipId(context.FleetId, 1), Guid.NewGuid(), tick, action);
            ImmutableArray<ShipOrder> orders = tick switch
            {
                1 => [Order(new StartMove())],
                50 or 52 => [Order(new Refuel())],
                51 => [Order(new Fire()), Order(new Refuel())],
                _ => []
            };
            packets.Add(orders);
            return orders;
        }
    }
}
