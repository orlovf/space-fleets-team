using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

public sealed record TickOrders(int Tick, ImmutableArray<ShipOrder> Orders, ImmutableArray<OrderReceipt> Receipts);

// Single owner, one inbox per BattleState. Closing intake never advances the simulation.
public sealed class OrderInbox
{
    private readonly BattleState state;
    private readonly Side[] sides;
    private int tick;
    private bool open;
    private bool closed;
    private TickOrders? last;

    internal OrderInbox(BattleState state)
    {
        this.state = state;
        sides = state.Ready.Battle.Participants.Select((player, index) => new Side(this, player, index)).ToArray();
    }

    public IOrderSink Bind(PlayerId playerId) =>
        sides.FirstOrDefault(side => side.PlayerId == playerId)
        ?? throw new ArgumentException("Expected a participant of this battle.", nameof(playerId));

    public void OpenTick(int targetTick)
    {
        if (closed || open || targetTick != tick + 1 || tick != state.CurrentSnapshot.Tick ||
            targetTick > state.Ready.Battle.SelectedProfile.MaxTicks)
            throw new InvalidOperationException("Only the next tick of an active battle can be opened.");

        // Explicit submission and Advance without orders both pass through here.
        // A complete F-03 world can still be inspected at tick zero.
        var profile = state.Ready.Battle.SelectedProfile;
        if (profile != MotionCommands.BasicProfile)
            throw new NotSupportedException($"Unsupported battle profile '{profile.Key}'.");

        tick = targetTick;
        open = true;
    }

    internal TickOrders TakeForStep(int expectedTick)
    {
        if (tick < expectedTick)
            OpenTick(expectedTick);
        return CloseTick(expectedTick);
    }

    public TickOrders CloseTick(int targetTick)
    {
        if (closed || targetTick != tick || tick == 0)
            throw new InvalidOperationException("Expected the current order tick.");
        if (!open)
            return last!;

        // Preserve submission order within each side for diagnostics, independent of polling order.
        var receipts = sides.SelectMany(side => side.Current).ToImmutableArray();
        var orders = receipts.Where(receipt => receipt.Status == OrderStatus.Accepted)
            .Select(receipt => receipt.Order)
            .OrderBy(order => order.Action.Kind)
            .ThenBy(order => order.PlayerId == sides[0].PlayerId ? 0 : 1)
            .ThenBy(order => order.ShipId.Number)
            .ToImmutableArray();
        last = new TickOrders(tick, orders, receipts);
        open = false;
        foreach (var side in sides)
            side.ResetTick();
        return last;
    }

    public void Close()
    {
        if (state.Advancing)
            throw new InvalidOperationException("Busy");
        Seal();
    }

    internal void Seal()
    {
        open = false;
        closed = true;
        last = null;
        foreach (var side in sides)
        {
            side.ResetTick();
            side.Journal.Clear();
        }
    }

    private sealed class Side(OrderInbox inbox, BattleParticipant owner, int index) : IOrderSink
    {
        private readonly HashSet<(ShipId, ShipActionKind)> slots = new();
        private readonly int count = inbox.state.Ready.Settings.ShipsPerFleet;
        private long Capacity => 3L * count;
        internal PlayerId PlayerId => owner.PlayerId;
        internal List<OrderReceipt> Current { get; } = new();
        // Battle and player are fixed by the inbox and this binding respectively.
        internal Dictionary<Guid, OrderReceipt> Journal { get; } = new();

        internal void ResetTick()
        {
            Current.Clear();
            slots.Clear();
        }

        public ImmutableArray<OrderReceipt> SubmitBatch(ImmutableArray<ShipOrder> orders)
        {
            if (orders.IsDefault || orders.Length > Capacity || orders.Contains(null!))
                throw new ArgumentException("Expected a bounded batch of non-null orders.", nameof(orders));

            // Preflight the entire batch before reserving any slots, including across split submissions.
            if (inbox.open && orders.Length > Capacity - Current.Count)
            {
                var newKeys = new HashSet<Guid>();
                foreach (var order in orders)
                {
                    if (RoutingError(order) is null && !Journal.ContainsKey(order.OrderId))
                        newKeys.Add(order.OrderId);
                }
                if (newKeys.Count > Capacity - Current.Count)
                    throw new ArgumentException("Batch exceeds the remaining order capacity.", nameof(orders));
            }
            return orders.Select(Submit).ToImmutableArray();
        }

        private OrderRejectionReason? RoutingError(ShipOrder order)
        {
            if (order.BattleId != inbox.state.Ready.Battle.BattleId)
                return OrderRejectionReason.WrongBattle;
            if (order.PlayerId != PlayerId)
                return OrderRejectionReason.WrongPlayer;
            return order.OrderId == Guid.Empty ? OrderRejectionReason.EmptyOrderId : null;
        }

        public OrderReceipt Submit(ShipOrder order)
        {
            ArgumentNullException.ThrowIfNull(order);
            if (!inbox.open)
                return new(order, OrderStatus.Closed);
            if (RoutingError(order) is { } error)
                return new(order, OrderStatus.Rejected, error);

            if (Journal.TryGetValue(order.OrderId, out var previous))
                return previous.Order == order ? previous : new(order, OrderStatus.Conflict);
            if (Current.Count >= Capacity)
                return new(order, OrderStatus.CapacityExceeded);

            var reason = TryReserve(order);
            var receipt = new OrderReceipt(order, reason is null ? OrderStatus.Accepted : OrderStatus.Rejected, reason);
            Journal.Add(order.OrderId, receipt);
            Current.Add(receipt);
            return receipt;
        }

        private OrderRejectionReason? TryReserve(ShipOrder order)
        {
            if (order.TargetTick < inbox.tick)
                return OrderRejectionReason.StaleTick;
            if (order.TargetTick > inbox.tick)
                return OrderRejectionReason.FutureTick;
            if (order.FleetId != owner.FleetId || order.ShipId.FleetId != owner.FleetId)
                return OrderRejectionReason.ForeignFleet;
            if (order.ShipId.Number < 1 || order.ShipId.Number > count)
                return OrderRejectionReason.UnknownShip;

            var ship = inbox.state.Ships[index * count + order.ShipId.Number - 1];
            if (ship.Id != order.ShipId || ship.PlayerId != PlayerId)
                return OrderRejectionReason.UnknownShip;
            if (!ship.IsActive)
                return OrderRejectionReason.InactiveShip;
            if (order.Action is null)
                return OrderRejectionReason.MissingAction;
            if (order.Action is Turn { DeltaDegrees: 0 or < -180 or > 180 })
                return OrderRejectionReason.InvalidTurn;
            return slots.Add((order.ShipId, order.Action.Kind)) ? null : OrderRejectionReason.SlotTaken;
        }
    }
}
