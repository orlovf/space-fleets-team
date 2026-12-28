using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// All changes, including events, belong to the uncommitted tick.
internal sealed class MotionStep(BattleReady ready, BattleRules rules, TickDraft tick)
{
    private readonly ShipSnapshot[] draft = tick.Ships;
    private readonly List<BattleEvent> events = tick.Events;

    internal (BattleSnapshot Snapshot, ImmutableArray<RocketFlight> Flights) Execute(
        TickOrders batch, ImmutableArray<RocketFlight> flights, TimeProvider clock)
    {
        foreach (var receipt in batch.Receipts)
        {
            if (receipt.Status == OrderStatus.Rejected)
                events.Add(ForOrder(receipt.Order, BattleEventKind.OrderRejected, receipt.Reason));
        }

        // OrderInbox supplies the phase order before any object moves.
        foreach (var order in batch.Orders)
        {
            var offset = order.PlayerId == ready.Battle.Participants[0].PlayerId ? 0 : ready.Settings.ShipsPerFleet;
            Apply(order, offset + order.ShipId.Number - 1);
        }

        if (rules.Meteors is { } schedule)
            new SpawnMeteorsCommand(schedule, ready.Battle.BattleId, ready.Settings, batch.Tick, tick.Spawn).Execute();

        var ships = new ShipPath[draft.Length];
        for (var index = 0; index < draft.Length; index++)
        {
            var ship = draft[index];
            var until = ship.IsActive && ship.Speed != 0 ? Move(index, ship) : 1;
            ships[index] = new ShipPath(ship, draft[index], until);
        }
        var active = flights.AddRange(tick.Launches);
        var paths = ImmutableArray.CreateBuilder<RocketPath>(active.Length);
        foreach (var flight in active)
            paths.Add(flight.Advance(ready.Settings, BattleState.TickSeconds));
        var meteorPaths = tick.MoveMeteors();
        events.Add(new BattleEvent(BattleEventKind.ObjectsMoved));

        var losses = CollisionResolver.Resolve(ships, paths, meteorPaths);
        events.AddRange(losses.Events);
        tick.ApplyMeteorLosses(meteorPaths, losses.Meteors);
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
            Tanker = tick.Tanker,
            Meteors = tick.Meteors.IsEmpty ? [] : tick.Meteors.Select(flight => flight.Current).ToImmutableArray(),
            MeteorPaths = meteorPaths.MoveToImmutable(),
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
                command = rules.Commands.Turn(target, turn.DeltaDegrees);
                success = BattleEventKind.ShipTurned;
                break;
            case Fire:
                FireRocket(order, index);
                return;
            case Refuel:
                RefuelShip(order, index, target);
                return;
            case StartMove:
                command = rules.Commands.StartMove(target);
                success = BattleEventKind.MovementStarted;
                break;
            default:
                throw new InvalidOperationException("Unsupported action in a closed order batch.");
        }

        if (!command.Execute())
        {
            events.Add(ForOrder(order, BattleEventKind.OrderRejected, command.RejectionReason));
            return;
        }
        if (success == BattleEventKind.MovementStarted)
            tick.RememberStart(index);
        draft[index] = target.Snapshot();
        events.Add(ForOrder(order, success));
    }

    private void RefuelShip(ShipOrder order, int index, ShipMotionAdapter target)
    {
        // Only turns precede this phase. Positions are unchanged, but earlier requests can consume stock.
        var tanker = tick.Tanker!;
        var source = new TankerAdapter(tanker);
        var distance = double.Hypot(target.X - tanker.X, target.Y - tanker.Y);
        var command = rules.Refuel(target, source, distance);
        if (!command.Execute())
        {
            events.Add(ForOrder(order, BattleEventKind.OrderRejected, command.RejectionReason));
            return;
        }

        draft[index] = target.Snapshot();
        tick.Tanker = source.Snapshot();
        events.Add(ForOrder(order, BattleEventKind.ShipRefueled) with { FuelTransferred = command.Transferred });
    }

    private void FireRocket(ShipOrder order, int index)
    {
        var id = new RocketId(order.BattleId, order.PlayerId, order.OrderId);
        var context = new FireContext(draft[index], id);
        var command = rules.Fire(context);
        if (!command.Execute())
        {
            events.Add(ForOrder(order, BattleEventKind.OrderRejected, command.RejectionReason));
            return;
        }
        var rocket = context.Weapon.Pending ?? throw new InvalidOperationException("Fire succeeded without a rocket.");
        if (rocket.Id != id)
            throw new InvalidOperationException("Rocket identity does not match the fire order.");
        draft[index] = context.Snapshot();
        tick.Launches.Add(new RocketFlight(rocket));
        events.Add(ForOrder(order, BattleEventKind.ShipFired));
    }

    private double Move(int index, ShipSnapshot ship)
    {
        var target = new ShipMotionAdapter(ship) { Run = tick.Runs[index] };
        var command = rules.Move(target, ready.Settings);
        if (command.Execute())
        {
            draft[index] = target.Snapshot();
            tick.Runs[index] = target.Run;
            return target.EndFraction;
        }
        tick.RejectMove(index, command.RejectionReason);
        return 1;
    }

    private static BattleEvent ForOrder(ShipOrder order, BattleEventKind kind, OrderRejectionReason? reason = null) =>
        new(kind, order.ShipId, order.PlayerId, order.OrderId, reason);
}
