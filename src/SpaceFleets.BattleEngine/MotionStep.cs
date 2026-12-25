using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// All changes, including events, belong to the uncommitted tick.
internal sealed class MotionStep(BattleReady ready, MotionCommands commands, ShipSnapshot[] draft)
{
    private readonly List<BattleEvent> events = new();
    private readonly List<RocketFlight> launches = new();
    private readonly Dictionary<int, (ShipSnapshot Before, int EventIndex)> starts = new();

    internal (BattleSnapshot Snapshot, ImmutableArray<RocketFlight> Flights) Execute(
        TickOrders batch, ImmutableArray<RocketFlight> flights)
    {
        foreach (var receipt in batch.Receipts)
        {
            if (receipt.Status == OrderStatus.Rejected)
                events.Add(ForOrder(receipt.Order, BattleEventKind.OrderRejected, receipt.Reason));
        }

        // OrderInbox sorts turns, starts and shots before any object moves.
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
        var paths = ImmutableArray.CreateBuilder<RocketPath>(flights.Length + launches.Count);
        var nextFlights = ImmutableArray.CreateBuilder<RocketFlight>();
        var survivors = ImmutableArray.CreateBuilder<RocketSnapshot>();
        foreach (var flight in flights)
            AdvanceFlight(flight);
        foreach (var flight in launches)
            AdvanceFlight(flight);
        events.Add(new BattleEvent(BattleEventKind.ObjectsMoved));

        void AdvanceFlight(RocketFlight flight)
        {
            var path = flight.Advance(ready.Settings, BattleState.TickSeconds);
            paths.Add(path);
            if (path.Exited)
                return;
            survivors.Add(path.End);
            nextFlights.Add(flight with { Current = path.End, CompletedTicks = flight.CompletedTicks + 1 });
        }
        var snapshot = new BattleSnapshot(ready.Battle.BattleId, batch.Tick, draft.ToImmutableArray())
        {
            Events = events.ToImmutableArray(),
            Rockets = survivors.ToImmutable(),
            RocketPaths = paths.MoveToImmutable()
        };
        return (snapshot, nextFlights.ToImmutable());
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
            case Fire:
                FireRocket(order, ship);
                return;
            default: // StartMove is the remaining action in the closed set.
                command = commands.StartMove(target);
                success = BattleEventKind.MovementStarted;
                break;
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

    private void FireRocket(ShipOrder order, ShipSnapshot ship)
    {
        var weapon = new ShipWeaponAdapter(ship);
        var command = commands.Fire(weapon, new RocketId(order.BattleId, order.PlayerId, order.OrderId));
        if (!command.Execute())
        {
            events.Add(ForOrder(order, BattleEventKind.OrderRejected, command.RejectionReason));
            return;
        }
        var rocket = weapon.Pending ?? throw new System.InvalidOperationException("Fire succeeded without a rocket.");
        launches.Add(new RocketFlight(rocket));
        events.Add(ForOrder(order, BattleEventKind.ShipFired));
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
