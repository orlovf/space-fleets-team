using System;
using System.Collections.Generic;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class FuelTests
{
    [Fact]
    public void MatchedFuelAndBasicBattlesRunIndependentlyAndFuelReplaysWithoutOrders()
    {
        var clock = new BattleFlow();
        var service = new MatchmakingService(clock, LocalBattleSetup.Profiles);
        var options = new BattleSetupOptions(ShipsPerFleet: 1, InitialSpeed: 50);
        var initializer = new BattleInitializer(clock, service, options);
        var fuel = Match(1, LocalBattleSetup.Fuel);
        var basic = Match(3, LocalBattleSetup.Basic);
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [fuel.Participants[0].Bot] = () => new LocalTestBot(),
            [fuel.Participants[1].Bot] = () => new LocalTestBot()
        });
        var host = new BattleHost(initializer, LocalBattleSetup.CreateFactory(bots), service.Terminate, clock);
        Assert.True(host.PrepareAndStart(fuel.BattleId));
        Assert.True(host.PrepareAndStart(basic.BattleId));
        var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(fuel, options));
        var replay = BattleState.ForReplay(ready, clock);
        var initial = Assert.IsType<BattleSnapshot>(host.GetSnapshot(fuel.BattleId));
        Assert.Equal(replay.InitialSnapshot, initial);

        for (var tick = 1; tick <= 1200; tick++)
        {
            var limited = host.Advance(fuel.BattleId, tick);
            var free = host.Advance(basic.BattleId, tick);
            Assert.Equal(replay.Advance(tick), limited);
            Assert.All(free.Ships, ship => Assert.Null(ship.Fuel));
            Assert.All(limited.Ships, ship => Assert.Equal(Math.Max(0, 100 - tick), ship.Fuel));
            if (tick < 100)
                Assert.Equal(150 + 5 * tick, limited.Ships[0].X, precision: 10);
            else
                Assert.Equal(650, limited.Ships[0].X);
            if (tick == 100)
                Assert.DoesNotContain(limited.Events, e => e.Kind == BattleEventKind.MovementRejected);
            if (tick == 101)
            {
                Assert.Equal(655, free.Ships[0].X, precision: 10);
                Assert.Equal(50, limited.Ships[0].Speed);
                Assert.Contains(limited.Events, e => e.Kind == BattleEventKind.MovementRejected &&
                    e.ShipId == limited.Ships[0].Id && e.OrderId is null &&
                    e.Reason == OrderRejectionReason.InsufficientFuel);
                Assert.Same(limited, host.Advance(fuel.BattleId, tick));
            }
        }
        Assert.All(initial.Ships, ship => Assert.Equal(100, ship.Fuel));
        Assert.Equal(BattleResultReason.TickLimit, replay.Result!.Reason);
        Assert.Equal(fuel.SelectedProfile.Key, replay.Result.Profile);

        BattleCreated Match(int player, RuleProfile profile)
        {
            var first = clock.NewRequest(player) with { AcceptedProfiles = [profile.Key] };
            var second = clock.NewRequest(player + 1) with { AcceptedProfiles = [profile.Key] };
            Assert.Equal(OperationStatus.Applied, service.SubmitApplication(first));
            Assert.Equal(OperationStatus.Applied, service.SubmitApplication(second));
            var group = Assert.IsType<GroupSnapshot>(service.TryMatch(clock));
            Assert.Equal(profile, group.SelectedProfile);
            Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, first.PlayerId)));
            Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, second.PlayerId)));
            var id = Assert.IsType<BattleId>(service.GetGroup(group.GroupId)!.BattleId);
            Assert.Equal(BattleDeliveryStatus.Delivered, service.DeliverBattle(id, initializer).Status);
            Assert.Equal(ConnectionResult.Connected, initializer.Connect(id, first.PlayerId));
            Assert.Equal(ConnectionResult.Started, initializer.Connect(id, second.PlayerId));
            return Assert.IsType<BattleCreated>(service.GetBattle(id));
        }
    }

    [Fact]
    public void StartingAgainstTheWallIsFreeAndTheOtherShipPaysForItsOwnMovement()
    {
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = LocalBattleSetup.Fuel };
        var options = new BattleSetupOptions(SideInset: 20, ShipsPerFleet: 1);
        var state = BattleState.ForReplay(BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options)));
        state.Orders.OpenTick(1);
        foreach (var ship in state.InitialSnapshot.Ships)
        {
            ShipOrder Order(ShipAction action) =>
                new(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id, Guid.NewGuid(), 1, action);
            var sink = state.Orders.Bind(ship.PlayerId);
            if (ship.X == 20)
                sink.Submit(Order(new Turn(180)));
            sink.Submit(Order(new StartMove()));
        }

        var first = state.Advance(1);
        Assert.Equal(state.InitialSnapshot.Ships[0] with { HeadingDegrees = 180 }, first.Ships[0]);
        Assert.Equal(state.InitialSnapshot.Ships[1] with { X = 975, Speed = 50, Fuel = 99 }, first.Ships[1]);
        Assert.DoesNotContain(first.Events, e => e.Kind == BattleEventKind.OrderRejected);
        var second = state.Advance(2);
        Assert.Equal(first.Ships[0], second.Ships[0]);
        Assert.Equal(98, second.Ships[1].Fuel);
    }

    [Fact]
    public void LastPartialStepConsumesOneAndEmptyRestartPreservesTurnAndShot()
    {
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = LocalBattleSetup.Fuel };
        // The wall is 498 units from the starting center. Step 100 travels only 3 units.
        var options = new BattleSetupOptions(Width: 668, ShipsPerFleet: 1, InitialSpeed: 50);
        var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options));
        var state = BattleState.ForReplay(ready);
        for (var tick = 1; tick < 100; tick++)
            state.Advance(tick);
        Assert.Equal(1, state.CurrentSnapshot.Ships[0].Fuel);
        var ship = state.Advance(100).Ships[0];
        Assert.Equal(648, ship.X);
        Assert.Equal(0, ship.Speed);
        Assert.Equal(0, ship.Fuel);

        state.Orders.OpenTick(101);
        var start = Order(new StartMove());
        var sink = state.Orders.Bind(ship.PlayerId);
        var receipt = sink.Submit(start);
        Assert.Equal(OrderStatus.Accepted, receipt.Status);
        Assert.Same(receipt, sink.Submit(start));
        sink.Submit(Order(new Turn(180)));
        sink.Submit(Order(new Fire()));
        var failed = state.Advance(101);
        Assert.Equal(ship with { HeadingDegrees = 180 }, failed.Ships[0]);
        Assert.Single(failed.Rockets);
        Assert.DoesNotContain(failed.Events, e => e.Kind == BattleEventKind.MovementStarted);
        Assert.Single(failed.Events, e => e.Kind == BattleEventKind.OrderRejected &&
            e.OrderId == start.OrderId && e.Reason == OrderRejectionReason.InsufficientFuel);
        Assert.Same(failed, state.Advance(101));

        ShipOrder Order(ShipAction action) =>
            new(battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id, Guid.NewGuid(), 101, action);
    }
}
