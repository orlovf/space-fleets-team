using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// All changes, including events, belong to the uncommitted tick.
internal sealed class MotionStep(BattleReady ready, MotionCommands commands, ShipSnapshot[] draft, MotionRun[] runs)
{
    private readonly List<BattleEvent> events = new();
    private readonly List<RocketFlight> launches = new();
    private readonly Dictionary<int, (ShipSnapshot Before, int EventIndex)> starts = new();

    internal (BattleSnapshot Snapshot, ImmutableArray<RocketFlight> Flights) Execute(
        TickOrders batch, ImmutableArray<RocketFlight> flights, TimeProvider clock)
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

        var ships = new ShipPath[draft.Length];
        for (var index = 0; index < draft.Length; index++)
        {
            var ship = draft[index];
            var until = ship.IsActive && ship.Speed != 0 ? Move(index, ship) : 1;
            ships[index] = new ShipPath(ship, draft[index], until);
        }
        var active = flights.AddRange(launches);
        var paths = ImmutableArray.CreateBuilder<RocketPath>(active.Length);
        foreach (var flight in active)
            paths.Add(flight.Advance(ready.Settings, BattleState.TickSeconds));
        events.Add(new BattleEvent(BattleEventKind.ObjectsMoved));

        var losses = CollisionResolver.Resolve(ships, paths);
        events.AddRange(losses.Events);
        for (var index = 0; index < ships.Length; index++)
        {
            if (losses.Ships.TryGetValue(ships[index].Start.Id, out var time))
                draft[index] = Destroy(ships[index], time);
        }

        var nextFlights = ImmutableArray.CreateBuilder<RocketFlight>();
        var survivors = ImmutableArray.CreateBuilder<RocketSnapshot>();
        for (var index = 0; index < active.Length; index++)
        {
            var flight = active[index];
            var path = paths[index];
            if (losses.Rockets.TryGetValue(path.Start.Id, out var time))
            {
                paths[index] = UntilImpact(path, time);
                continue;
            }
            if (path.Exited)
                continue;
            survivors.Add(path.End);
            nextFlights.Add(flight with { Current = path.End, CompletedTicks = flight.CompletedTicks + 1 });
        }
        var result = TickOutcome.Evaluate(ready.Battle, batch.Tick, draft, events, clock);
        var snapshot = new BattleSnapshot(ready.Battle.BattleId, batch.Tick, draft.ToImmutableArray())
        {
            Result = result,
            Events = events.ToImmutableArray(),
            Rockets = survivors.ToImmutable(),
            RocketPaths = paths.MoveToImmutable()
        };
        return (snapshot, nextFlights.ToImmutable());
    }

    private static ShipSnapshot Destroy(ShipPath path, double time)
    {
        var fraction = time >= path.EndFraction ? 1 : time / path.EndFraction;
        return path.End with
        {
            X = double.Lerp(path.Start.X, path.End.X, fraction),
            Y = double.Lerp(path.Start.Y, path.End.Y, fraction),
            Speed = 0,
            IsActive = false
        };
    }

    private static RocketPath UntilImpact(RocketPath path, double time)
    {
        var fraction = time >= path.EndFraction ? 1 : time / path.EndFraction;
        var end = path.End with
        {
            X = double.Lerp(path.Start.X, path.End.X, fraction),
            Y = double.Lerp(path.Start.Y, path.End.Y, fraction)
        };
        return new RocketPath(path.Start, end, time, Exited: false);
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
        var rocket = weapon.Pending ?? throw new InvalidOperationException("Fire succeeded without a rocket.");
        launches.Add(new RocketFlight(rocket));
        events.Add(ForOrder(order, BattleEventKind.ShipFired));
    }

    private double Move(int index, ShipSnapshot ship)
    {
        var target = new ShipMotionAdapter(ship) { Run = runs[index] };
        var command = commands.Move(target, ready.Settings);
        if (command.Execute())
        {
            draft[index] = target.Snapshot();
            runs[index] = target.Run;
            return target.EndFraction;
        }
        if (starts.TryGetValue(index, out var start))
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
        return 1;
    }

    private static BattleEvent ForOrder(ShipOrder order, BattleEventKind kind, OrderRejectionReason? reason = null) =>
        new(kind, order.ShipId, order.PlayerId, order.OrderId, reason);
}
