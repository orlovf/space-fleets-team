using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class RefuelContentionTests
{
    [Theory]
    [InlineData(153, 0)]
    [InlineData(154, 1)]
    public void LastUnitGoesToThePrioritySideRegardlessOfPollingOrder(int contestedTick, int first)
    {
        var source = BattleStateTests.CreateReady();
        // Both ships travel 152 units to the opposite wall, always within range.
        var ready = source with
        {
            Battle = source.Battle with { SelectedProfile = BattleRules.FuelRefuelProfile },
            Settings = source.Settings with { Width = 200, SideInset = 33, InitialSpeed = 10 },
            Ships = [source.Ships[0] with { X = 33, Speed = 10, Fuel = 100 },
                source.Ships[1] with { X = 167, Speed = 10, Fuel = 100 }],
            Tanker = new TankerSnapshot(100, 240, 300)
        };
        var normal = BattleState.ForReplay(ready);
        var reverse = BattleState.ForReplay(ready);
        for (var tick = 1; tick < contestedTick; tick++)
        {
            // 4 full transfers per ship, then 29 and 30 leave a single unit.
            if (tick is 31 or 61 or 91 or 121)
                SubmitBoth(tick, 0, 1);
            if (tick == 150)
                SubmitBoth(tick, 0);
            if (tick == 151)
                SubmitBoth(tick, 1);

            var step = normal.Advance(tick);
            Assert.Equal(step, reverse.Advance(tick));
            Assert.Equal(500 - 2 * Math.Min(tick, 152), Total(step));
            if (tick == 150)
                Assert.Equal(29, Assert.Single(step.Events, e => e.Kind == BattleEventKind.ShipRefueled).FuelTransferred);
        }

        var before = normal.CurrentSnapshot;
        Assert.All(before.Ships, ship => Assert.Equal(0, ship.Speed));
        var orders = SubmitBoth(contestedTick, 0, 1);
        var result = normal.Advance(contestedTick);
        Assert.Equal(result, reverse.Advance(contestedTick));
        Assert.Same(result, normal.Advance(contestedTick));
        Assert.Equal(0, result.Tanker!.Stock);
        Assert.Equal(Total(before), Total(result));
        Assert.Equal(before.Ships[first] with { Fuel = before.Ships[first].Fuel + 1 }, result.Ships[first]);
        Assert.Equal(before.Ships[1 - first], result.Ships[1 - first]);
        var success = Assert.Single(result.Events, e => e.Kind == BattleEventKind.ShipRefueled);
        Assert.Equal(orders[first].OrderId, success.OrderId);
        Assert.Equal(1, success.FuelTransferred);
        var refused = Assert.Single(result.Events, e => e.Kind == BattleEventKind.OrderRejected);
        Assert.Equal(orders[1 - first].OrderId, refused.OrderId);
        Assert.Equal(OrderRejectionReason.TankerEmpty, refused.Reason);

        Assert.Equal(1, before.Tanker!.Stock);
        Assert.Equal(97, before.Ships[0].Fuel);
        Assert.Equal(98, before.Ships[1].Fuel);
        Assert.Equal(300, normal.InitialSnapshot.Tanker!.Stock);

        ShipOrder[] SubmitBoth(int tick, params int[] indices)
        {
            var orders = indices.Select(i => ready.Ships[i]).Select(ship =>
                new ShipOrder(ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId,
                    ship.Id, Guid.NewGuid(), tick, new Refuel())).ToArray();
            normal.Orders.OpenTick(tick);
            reverse.Orders.OpenTick(tick);
            foreach (var order in orders)
                Assert.Equal(OrderStatus.Accepted, normal.Orders.Bind(order.PlayerId).Submit(order).Status);
            foreach (var order in orders.Reverse())
                Assert.Equal(OrderStatus.Accepted, reverse.Orders.Bind(order.PlayerId).Submit(order).Status);
            return orders;
        }
    }

    private static int Total(BattleSnapshot snapshot) =>
        snapshot.Tanker!.Stock + snapshot.Ships.Sum(ship => ship.Fuel!.Value);
}
