using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// All changes, including events, belong to the uncommitted tick.
internal sealed class MotionStep(BattleReady ready, MotionCommands commands, ShipSnapshot[] draft)
{
    private readonly List<BattleEvent> events = new();
    private readonly Dictionary<int, (ShipSnapshot Before, int EventIndex)> starts = new();

    internal ImmutableArray<BattleEvent> Execute(TickOrders batch)
    {
        foreach (var receipt in batch.Receipts)
        {
            if (receipt.Status == OrderStatus.Rejected)
                events.Add(ForOrder(receipt.Order, BattleEventKind.OrderRejected, receipt.Reason));
        }

        // OrderInbox has already sorted all turns before all starts.
        foreach (var order in batch.Orders)
        {
            var offset = order.PlayerId == ready.Battle.Participants[0].PlayerId ? 0 : ready.Settings.ShipsPerFleet;
            Apply(order, offset + order.ShipId.Number - 1);
        }

        for (var index = 0; index < draft.Length; index++)
        {
            var ship = draft[index];
            if (ship.IsActive && ship.Speed != 0)
                Move(index, ship);
        }
        events.Add(new BattleEvent(BattleEventKind.ObjectsMoved));
        return events.ToImmutableArray();
    }

    private void Apply(ShipOrder order, int index)
    {
        var ship = draft[index];
        var target = new ShipMotionAdapter(ship);
        ICommand command;
        BattleEventKind success;
        switch (order.Action)
        {
            case Turn turn:
                command = commands.Turn(target, turn.DeltaDegrees);
                success = BattleEventKind.ShipTurned;
                break;
            case StartMove:
                command = commands.StartMove(target);
                success = BattleEventKind.MovementStarted;
                break;
            default:
                events.Add(ForOrder(order, BattleEventKind.OrderRejected, OrderRejectionReason.UnsupportedAction));
                return;
        }

        if (!command.Execute())
        {
            events.Add(ForOrder(order, BattleEventKind.OrderRejected, command.RejectionReason));
            return;
        }
        if (success == BattleEventKind.MovementStarted)
            starts.Add(index, (ship, events.Count));
        draft[index] = target.Snapshot();
        events.Add(ForOrder(order, success));
    }

    private void Move(int index, ShipSnapshot ship)
    {
        var target = new ShipMotionAdapter(ship);
        var command = commands.Move(target, ready.Settings);
        if (command.Execute())
        {
            draft[index] = target.Snapshot();
        }
        else if (starts.TryGetValue(index, out var start))
        {
            // Starting the drive and its first displacement form one action. Keep the prior turn.
            draft[index] = start.Before;
            events[start.EventIndex] = events[start.EventIndex] with
            {
                Kind = BattleEventKind.OrderRejected,
                Reason = command.RejectionReason
            };
        }
        else
        {
            events.Add(new BattleEvent(BattleEventKind.MovementRejected, ship.Id, ship.PlayerId,
                Reason: command.RejectionReason));
        }
    }

    private static BattleEvent ForOrder(ShipOrder order, BattleEventKind kind, OrderRejectionReason? reason = null) =>
        new(kind, order.ShipId, order.PlayerId, order.OrderId, reason);
}
