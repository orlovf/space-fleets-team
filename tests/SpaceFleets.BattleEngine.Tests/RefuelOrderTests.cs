using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class RefuelOrderTests
{
    private static BattleState CreateState()
    {
        var ready = BattleStateTests.CreateReady();
        return new BattleState(ready with
        {
            Settings = ready.Settings with { ShipsPerFleet = 2, InitialSpeed = 0 },
            Ships = [.. ready.Ships.SelectMany(s => new[] { 1, 2 }.Select(n => s with
            {
                Id = new ShipId(s.Id.FleetId, n), Speed = 0, Y = n * 160
            }))]
        });
    }

    private static ShipOrder Order(BattleState state, int index, ShipAction action, int tick = 1)
    {
        var ship = state.Ships[index];
        return new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), tick, action);
    }

    [Fact]
    public void DisabledRefuelIsJournalledOnceAndCannotStartTheDrive()
    {
        var state = CreateState();
        var order = Order(state, 0, new Refuel());
        var sink = state.Orders.Bind(order.PlayerId);
        state.Orders.OpenTick(1);
        var refused = sink.Submit(order);
        Assert.Equal(OrderStatus.Rejected, refused.Status);
        Assert.Equal(OrderRejectionReason.UnsupportedAction, refused.Reason);
        Assert.Same(refused, sink.Submit(order with { Action = new Refuel() }));
        Assert.Equal(OrderStatus.Conflict, sink.Submit(order with { Action = new StartMove() }).Status);
        var snapshot = state.Advance(1);
        Assert.Null(snapshot.Tanker);
        Assert.Equal(state.InitialSnapshot.Ships.AsSpan(), snapshot.Ships.AsSpan());
        Assert.Single(snapshot.Events, e => e.Kind == BattleEventKind.OrderRejected &&
            e.OrderId == order.OrderId && e.Reason == OrderRejectionReason.UnsupportedAction);
        Assert.DoesNotContain(snapshot.Events, e => e.Kind == BattleEventKind.MovementStarted);
        state.Orders.OpenTick(2);
        Assert.Same(refused, sink.Submit(order));
        Assert.Empty(state.Orders.CloseTick(2).Receipts);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void PhaseOrderUsesShipNumberAndAlternatingSideOnlyForRefuel(bool reverse)
    {
        var state = CreateState();
        // Exercise intake in isolation. No executable profile permits a transfer yet.
        var inbox = new OrderInbox(state, refuelEnabled: true);
        for (var tick = 1; tick <= 2; tick++)
        {
            inbox.OpenTick(tick);
            var submissions = new[] { 3, 0, 2, 1 }.SelectMany(index =>
                new ShipAction[] { new Fire(), new StartMove(), new Refuel(), new Turn(90) }
                    .Select(action => Order(state, index, action, tick))).ToArray();
            if (reverse)
                Array.Reverse(submissions);
            foreach (var order in submissions)
                Assert.Equal(OrderStatus.Accepted, inbox.Bind(order.PlayerId).Submit(order).Status);
            var batch = inbox.CloseTick(tick);
            Assert.Same(batch, inbox.CloseTick(tick));
            Assert.Equal(16, batch.Orders.Length);
            var sideOrder = new[] { 0, 1, 2, 3 };
            var refuelOrder = tick == 1 ? new[] { 0, 2, 1, 3 } : new[] { 2, 0, 3, 1 };
            var expected = new[] { ShipActionKind.Turn, ShipActionKind.Refuel, ShipActionKind.StartMove, ShipActionKind.Fire }
                .SelectMany(kind => (kind == ShipActionKind.Refuel ? refuelOrder : sideOrder)
                    .Select(i => (kind, state.Ships[i].Id)));
            Assert.Equal(expected, batch.Orders.Select(o => (o.Action.Kind, o.ShipId)));
            Assert.Equal(submissions.OrderBy(o => o.PlayerId == state.Ships[0].PlayerId ? 0 : 1),
                batch.Receipts.Select(r => r.Order));
            state.Advance(tick);
        }
    }

    [Theory]
    [InlineData(false, 6)]
    [InlineData(true, 8)]
    public void SplitBatchPreflightAndSingleSubmissionShareTheSameQuota(bool enabled, int capacity)
    {
        var state = CreateState();
        var inbox = new OrderInbox(state, enabled);
        var sink = inbox.Bind(state.Ships[0].PlayerId);
        inbox.OpenTick(1);
        var orders = Enumerable.Range(0, capacity + 1).Select(_ => Order(state, 0, new Refuel())).ToArray();
        Assert.Throws<ArgumentException>(() => sink.SubmitBatch([.. orders]));
        var first = sink.Submit(orders[0]);
        Assert.Equal(enabled ? OrderStatus.Accepted : OrderStatus.Rejected, first.Status);
        Assert.Throws<ArgumentException>(() => sink.SubmitBatch([.. orders.Skip(1)]));
        var receipts = sink.SubmitBatch([.. orders.Take(capacity)]);
        Assert.Same(first, receipts[0]);
        Assert.All(receipts.Skip(1), r => Assert.Equal(enabled ? OrderRejectionReason.SlotTaken :
            OrderRejectionReason.UnsupportedAction, r.Reason));
        Assert.Equal(OrderStatus.CapacityExceeded, sink.Submit(orders[^1]).Status);
        var repeats = sink.SubmitBatch([orders[0], orders[0] with { Action = new Fire() }]);
        Assert.Same(first, repeats[0]);
        Assert.Equal(OrderStatus.Conflict, repeats[1].Status);
        var batch = inbox.CloseTick(1);
        Assert.Equal(receipts.AsSpan(), batch.Receipts.AsSpan());
        Assert.Equal(enabled ? 1 : 0, batch.Orders.Length);
    }

    [Fact]
    public void InvalidRefuelCannotReserveAValidSlot()
    {
        var state = CreateState();
        var inbox = new OrderInbox(state, refuelEnabled: true);
        var order = Order(state, 0, new Refuel());
        var sink = inbox.Bind(order.PlayerId);
        state.Ships[1] = state.Ships[1] with { IsActive = false };
        inbox.OpenTick(1);
        Assert.Equal(OrderRejectionReason.ForeignFleet, sink.Submit(Order(state, 2, new Refuel()) with
        {
            PlayerId = order.PlayerId
        }).Reason);
        Assert.Equal(OrderRejectionReason.UnknownShip, sink.Submit(Order(state, 0, new Refuel()) with
        {
            ShipId = new ShipId(order.FleetId, 3)
        }).Reason);
        Assert.Equal(OrderRejectionReason.InactiveShip, sink.Submit(Order(state, 1, new Refuel())).Reason);
        Assert.Equal(OrderRejectionReason.StaleTick, sink.Submit(Order(state, 0, new Refuel(), 0)).Reason);
        Assert.Equal(OrderRejectionReason.FutureTick, sink.Submit(Order(state, 0, new Refuel(), 2)).Reason);
        var receipt = sink.Submit(order);
        Assert.Equal(OrderStatus.Accepted, receipt.Status);
        Assert.Equal(OrderRejectionReason.SlotTaken, sink.Submit(Order(state, 0, new Refuel())).Reason);
        Assert.Equal(order, Assert.Single(inbox.CloseTick(1).Orders));
        state.Advance(1);
        inbox.OpenTick(2);
        Assert.Same(receipt, sink.Submit(order));
        Assert.Equal(OrderStatus.Conflict, sink.Submit(order with { TargetTick = 2 }).Status);
        Assert.Equal(OrderStatus.Accepted, sink.Submit(Order(state, 0, new Refuel(), 2)).Status);
    }
}
