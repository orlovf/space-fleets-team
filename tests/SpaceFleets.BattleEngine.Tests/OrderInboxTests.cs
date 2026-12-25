using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class OrderInboxTests
{
    private readonly BattleState state = new(BattleStateTests.CreateReady());
    private OrderInbox Inbox => state.Orders;
    private IOrderSink Left => Inbox.Bind(state.Ready.Battle.Participants[0].PlayerId);

    private ShipOrder Order(ShipAction? action = null, int tick = 1)
    {
        var ship = state.Ready.Ships[0];
        return new(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            Guid.NewGuid(), tick, action ?? new Fire());
    }

    private static void Reject(OrderReceipt receipt, OrderRejectionReason reason)
    {
        Assert.Equal(OrderStatus.Rejected, receipt.Status);
        Assert.Equal(reason, receipt.Reason);
    }

    [Fact]
    public void RoutingErrorsCannotReserveOrReadAReceipt()
    {
        var order = Order();
        Assert.Throws<ArgumentException>(() => Inbox.Bind(default));
        Assert.Throws<ArgumentNullException>(() => Left.Submit(null!));
        Assert.Equal(OrderStatus.Closed, Left.Submit(order).Status);
        Inbox.OpenTick(1);
        Reject(Left.Submit(order with { BattleId = default }), OrderRejectionReason.WrongBattle);
        Reject(Left.Submit(order with { PlayerId = default }), OrderRejectionReason.WrongPlayer);
        Reject(Left.Submit(order with { OrderId = Guid.Empty }), OrderRejectionReason.EmptyOrderId);
        var accepted = Left.Submit(order);
        Assert.Equal(OrderStatus.Accepted, accepted.Status);
        Reject(Left.Submit(order with { BattleId = default }), OrderRejectionReason.WrongBattle);
        Assert.Same(accepted, Assert.Single(Inbox.CloseTick(1).Receipts));
    }

    [Fact]
    public void SamePlayerAndOrderIdAreIndependentAcrossBattles()
    {
        var battle = state.Ready.Battle with { BattleId = new BattleId(Guid.NewGuid()) };
        var other = new BattleState(state.Ready with { Battle = battle });
        var first = Order();
        var second = first with { BattleId = battle.BattleId, Action = new StartMove() };
        var sink = other.Orders.Bind(first.PlayerId);
        Inbox.OpenTick(1);
        other.Orders.OpenTick(1);
        Assert.Equal(OrderStatus.Accepted, Left.Submit(first).Status);
        Reject(sink.Submit(first), OrderRejectionReason.WrongBattle);
        var accepted = sink.Submit(second);
        Assert.Equal(OrderStatus.Accepted, accepted.Status);
        Inbox.Close();
        Assert.Same(accepted, sink.Submit(second));
        Assert.Equal(second, Assert.Single(other.Orders.CloseTick(1).Orders));
    }

    [Fact]
    public void ReceiptLookupPrecedesCurrentTickAndShipChecks()
    {
        var order = Order(new Turn(90));
        Inbox.OpenTick(1);
        var receipt = Left.Submit(order);
        Assert.Equal(OrderStatus.Accepted, receipt.Status);
        Assert.Null(receipt.Reason);
        Assert.Same(receipt, Left.Submit(order with { Action = new Turn(90) }));
        foreach (var changed in new[]
        {
            order with { TargetTick = 2 }, order with { FleetId = default },
            order with { ShipId = default }, order with { Action = new Fire() },
            order with { Action = new Turn(-90) }
        })
            Assert.Equal(OrderStatus.Conflict, Left.Submit(changed).Status);
        var batch = Inbox.CloseTick(1);
        Assert.Equal(order, Assert.Single(batch.Orders));
        Assert.Same(receipt, Assert.Single(batch.Receipts));
        Assert.Equal(OrderStatus.Closed, Left.Submit(order).Status);

        state.Advance(1);
        state.Ships[0] = state.Ships[0] with { IsActive = false };
        Inbox.OpenTick(2);
        Assert.Same(receipt, Left.Submit(order));
        Assert.Equal(OrderStatus.Conflict, Left.Submit(order with { TargetTick = 2 }).Status);
        Reject(Left.Submit(Order(tick: 2)), OrderRejectionReason.InactiveShip);
        var next = Inbox.CloseTick(2);
        Assert.Empty(next.Orders);
        Assert.Single(next.Receipts);
        Assert.Equal(order, Assert.Single(batch.Orders));
    }

    [Fact]
    public void RejectedFutureOrderCannotBecomeAcceptedByRetryingLater()
    {
        Inbox.OpenTick(1);
        var future = Order(tick: 2);
        var denied = Left.Submit(future);
        Reject(denied, OrderRejectionReason.FutureTick);
        Reject(Left.Submit(Order(tick: 0)), OrderRejectionReason.StaleTick);
        Assert.Empty(Inbox.CloseTick(1).Orders);
        state.Advance(1);
        Inbox.OpenTick(2);
        Assert.Same(denied, Left.Submit(future));
        Assert.Equal(OrderStatus.Conflict, Left.Submit(future with { TargetTick = 1 }).Status);
        Reject(Left.Submit(Order()), OrderRejectionReason.StaleTick);
        var valid = future with { OrderId = Guid.NewGuid() };
        Assert.Equal(OrderStatus.Accepted, Left.Submit(valid).Status);
        Assert.Equal(valid, Assert.Single(Inbox.CloseTick(2).Orders));
    }

    [Fact]
    public void FleetAndShipMustBothBelongToBoundPlayer()
    {
        Inbox.OpenTick(1);
        var enemy = state.Ships[1];
        Reject(Left.Submit(Order() with { FleetId = enemy.Id.FleetId }), OrderRejectionReason.ForeignFleet);
        Reject(Left.Submit(Order() with { ShipId = enemy.Id }), OrderRejectionReason.ForeignFleet);
        Reject(Left.Submit(Order() with { FleetId = enemy.Id.FleetId, ShipId = enemy.Id }),
            OrderRejectionReason.ForeignFleet);
        Assert.Empty(Inbox.CloseTick(1).Orders);
    }

    [Theory]
    [InlineData(int.MinValue)]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(int.MaxValue)]
    public void InvalidShipNumberCannotAddressAnotherSide(int number)
    {
        Inbox.OpenTick(1);
        var order = Order();
        Reject(Left.Submit(order with { ShipId = new ShipId(order.FleetId, number) }), OrderRejectionReason.UnknownShip);
    }

    [Fact]
    public void CurrentShipIdentityAndOwnerAreChecked()
    {
        Inbox.OpenTick(1);
        var original = state.Ships[0];
        state.Ships[0] = original with { Id = state.Ships[1].Id };
        Reject(Left.Submit(Order()), OrderRejectionReason.UnknownShip);
        state.Ships[0] = original with { PlayerId = state.Ships[1].PlayerId };
        Reject(Left.Submit(Order()), OrderRejectionReason.UnknownShip);
    }

    [Theory]
    [InlineData(-181, -180)]
    [InlineData(0, 1)]
    [InlineData(181, 180)]
    public void InvalidTurnDoesNotReserveAnActionSlot(int invalid, int valid)
    {
        Inbox.OpenTick(1);
        var order = Order(new Turn(invalid));
        var before = state.Ships.ToArray();
        var denied = Left.Submit(order);
        Reject(denied, OrderRejectionReason.InvalidTurn);
        Assert.Equal(before, state.Ships);

        Assert.Same(denied, Left.Submit(order));
        Assert.Equal(before, state.Ships);

        Assert.Equal(OrderStatus.Conflict, Left.Submit(order with { Action = new Turn(valid) }).Status);
        Assert.Equal(before, state.Ships);

        var accepted = Order(new Turn(valid));
        Assert.Equal(OrderStatus.Accepted, Left.Submit(accepted).Status);
        Reject(Left.Submit(Order(new Turn(-valid))), OrderRejectionReason.SlotTaken);
        var batch = Inbox.CloseTick(1);
        Assert.Same(denied, Assert.Single(batch.Receipts, receipt => receipt.Order.OrderId == order.OrderId));
        Assert.Equal(accepted, Assert.Single(batch.Orders));
    }

    [Fact]
    public void SlotsResetOnlyAtTheNextTick()
    {
        Inbox.OpenTick(1);
        Reject(Left.Submit(Order() with { Action = null! }), OrderRejectionReason.MissingAction);
        Assert.Equal(OrderStatus.Accepted, Left.Submit(Order()).Status);
        Reject(Left.Submit(Order()), OrderRejectionReason.SlotTaken);
        var batch = Inbox.CloseTick(1);
        Assert.Single(batch.Orders);
        Assert.Equal(3, batch.Receipts.Length);
        state.Advance(1);
        Inbox.OpenTick(2);
        Assert.Equal(OrderStatus.Accepted, Left.Submit(Order(tick: 2)).Status);
        Assert.Equal(OrderStatus.Accepted, Left.Submit(Order(new StartMove(), 2)).Status);
        Reject(Left.Submit(Order(new StartMove(), 2)), OrderRejectionReason.SlotTaken);
        Assert.Equal(2, Inbox.CloseTick(2).Orders.Length);
    }

    [Fact]
    public void BatchLimitIsCheckedBeforeRegistrationAndAcrossBindings()
    {
        Inbox.OpenTick(1);
        var fire = Order();
        var turn = Order(new Turn(45));
        var move = Order(new StartMove());
        Assert.Throws<ArgumentException>(() => Left.SubmitBatch(default));
        Assert.Throws<ArgumentException>(() => Left.SubmitBatch([move, null!]));
        Assert.Throws<ArgumentException>(() => Left.SubmitBatch([turn, fire, move, fire]));
        var submitted = Left.SubmitBatch([fire, move, turn]);
        Assert.All(submitted, receipt => Assert.Equal(OrderStatus.Accepted, receipt.Status));
        Assert.Equal(OrderStatus.CapacityExceeded, Left.Submit(Order()).Status);
        Assert.Same(submitted[0], Left.Submit(fire));
        Assert.Equal(OrderStatus.Conflict, Left.Submit(move with { Action = new Fire() }).Status);
        var batch = Inbox.CloseTick(1);
        Assert.Equal(new[] { turn, move, fire }, batch.Orders);
        Assert.Equal(submitted.ToArray(), batch.Receipts);
        Assert.Equal(state.InitialSnapshot.Ships.AsSpan(), state.Ships.AsSpan());
    }

    [Fact]
    public void SplitBatchCannotPartiallyConsumeTheRemainingCapacity()
    {
        var fire = Order();
        var turn = Order(new Turn(15));
        var move = Order(new StartMove());
        var extra = Order(new Turn(30));
        Assert.Equal(OrderStatus.Closed, Assert.Single(Left.SubmitBatch([fire])).Status);
        Inbox.OpenTick(1);
        var original = Left.SubmitBatch([fire, turn]);
        Assert.Throws<ArgumentException>(() => Left.SubmitBatch([move, extra]));

        var replacement = move with { OrderId = extra.OrderId };
        var receipts = Left.SubmitBatch([fire, replacement, replacement]);
        Assert.Same(original[0], receipts[0]);
        Assert.Equal(OrderStatus.Accepted, receipts[1].Status);
        Assert.Same(receipts[1], receipts[2]);
        Assert.Same(receipts[1], Assert.Single(Left.SubmitBatch([replacement])));
        Reject(Assert.Single(Left.SubmitBatch([extra with { PlayerId = default }])), OrderRejectionReason.WrongPlayer);
        var batch = Inbox.CloseTick(1);
        Assert.Equal(new[] { turn, replacement, fire }, batch.Orders);
        Assert.Equal(3, batch.Receipts.Length);
    }

    [Fact]
    public void DifferentShipsHaveIndependentSlotsAndStablePhaseOrder()
    {
        var ready = state.Ready;
        var a = ready.Ships[0];
        var b = ready.Ships[1];
        ShipSnapshot Second(ShipSnapshot ship) => ship with { Id = new ShipId(ship.Id.FleetId, 2), Y = 320 };
        var other = new BattleState(ready with
        {
            Settings = ready.Settings with { ShipsPerFleet = 2 },
            Ships = [a, Second(a), b, Second(b)]
        });
        var left = other.Orders.Bind(a.PlayerId);
        var right = other.Orders.Bind(b.PlayerId);
        var fire = Order();
        var fire2 = fire with { OrderId = Guid.NewGuid(), ShipId = Second(a).Id };
        var turn = Order(new Turn(-1)) with { PlayerId = b.PlayerId, FleetId = b.Id.FleetId, ShipId = b.Id };
        other.Orders.OpenTick(1);
        right.Submit(turn);
        left.SubmitBatch([fire2, fire]);
        var batch = other.Orders.CloseTick(1);
        Assert.Equal(new[] { turn, fire, fire2 }, batch.Orders);
        Assert.Equal(new[] { fire2, fire, turn }, batch.Receipts.Select(r => r.Order));
    }

    [Fact]
    public void CannotOverwriteSkipOrReopenABatch()
    {
        Assert.Throws<InvalidOperationException>(() => Inbox.CloseTick(0));
        Assert.Throws<InvalidOperationException>(() => Inbox.OpenTick(2));
        Inbox.OpenTick(1);
        var order = Order();
        Left.Submit(order);
        Assert.Throws<InvalidOperationException>(() => Inbox.OpenTick(1));
        Assert.Throws<InvalidOperationException>(() => Inbox.CloseTick(2));
        var batch = Inbox.CloseTick(1);
        Assert.Equal(1, batch.Tick);
        Assert.Same(batch, Inbox.CloseTick(1));
        Assert.Equal(order, Assert.Single(batch.Orders));
        Assert.Throws<InvalidOperationException>(() => Inbox.OpenTick(1));
        Assert.Throws<InvalidOperationException>(() => Inbox.OpenTick(2));
        state.Advance(1);
        Inbox.OpenTick(2);
        Assert.Empty(Left.SubmitBatch([]));
        Inbox.Close();
        Inbox.Close();
        Assert.Throws<InvalidOperationException>(() => Inbox.OpenTick(3));
        Assert.Throws<InvalidOperationException>(() => Inbox.CloseTick(2));
        Assert.Equal(OrderStatus.Closed, Left.Submit(order).Status);
    }

    [Fact]
    public void Tick1200IsTheLastAdmissibleBatch()
    {
        for (var tick = 1; tick < 1200; tick++)
        {
            Inbox.OpenTick(tick);
            Assert.Empty(Inbox.CloseTick(tick).Orders);
            state.Advance(tick);
        }
        Inbox.OpenTick(1200);
        Reject(Left.Submit(Order(tick: 1201)), OrderRejectionReason.FutureTick);
        var final = Order(tick: 1200);
        Assert.Equal(OrderStatus.Accepted, Left.Submit(final).Status);
        Assert.Equal(final, Assert.Single(Inbox.CloseTick(1200).Orders));
        state.Advance(1200);
        Assert.Throws<InvalidOperationException>(() => Inbox.OpenTick(1201));
        Assert.Equal(0, state.InitialSnapshot.Tick);
    }
}
