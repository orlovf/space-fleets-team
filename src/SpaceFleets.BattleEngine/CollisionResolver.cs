using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal readonly record struct ShipPath(ShipSnapshot Start, ShipSnapshot End, double EndFraction);

internal sealed class CollisionLosses
{
    internal Dictionary<ShipId, double> Ships { get; } = new();
    internal Dictionary<RocketId, double> Rockets { get; } = new();
    internal List<BattleEvent> Events { get; } = new();
}

internal static class CollisionResolver
{
    private const double Simultaneous = 1e-9;
    private readonly record struct Contact(double Time, RocketId Rocket, ShipId Ship);

    private static IEnumerable<Contact> Candidates(IReadOnlyList<ShipPath> ships, IEnumerable<RocketPath> rockets)
    {
        foreach (var rocket in rockets)
        {
            var flight = FlightPath.FromRocket(rocket);
            foreach (var ship in ships)
            {
                if (!ship.Start.IsActive || ship.Start.Id.FleetId == rocket.Start.ShooterId.FleetId)
                    continue;
                if (ContactTime.First(flight, ship) is double time)
                    yield return new Contact(time, rocket.Start.Id, ship.Start.Id);
            }
        }
    }

    internal static CollisionLosses Resolve(IReadOnlyList<ShipPath> ships, IEnumerable<RocketPath> rockets)
    {
        var contacts = Candidates(ships, rockets)
            .OrderBy(c => c.Time)
            .ThenBy(c => c.Rocket.PlayerId.Value).ThenBy(c => c.Rocket.OrderId)
            .ThenBy(c => c.Ship.FleetId.Value).ThenBy(c => c.Ship.Number)
            .ToArray();
        var losses = new CollisionLosses();
        var group = new List<Contact>();
        var index = 0;
        while (index < contacts.Length)
        {
            // A discarded pair cannot set the time window for later live pairs.
            if (AlreadyLost(contacts[index], losses))
            {
                index++;
                continue;
            }
            var first = contacts[index].Time;
            // Round the inclusive bound outward by one ULP. Never extend it from later contacts.
            var limit = Math.BitIncrement(first + Simultaneous);
            group.Clear();
            do
            {
                var contact = contacts[index++];
                if (!AlreadyLost(contact, losses))
                    group.Add(contact);
            }
            while (index < contacts.Length && contacts[index].Time <= limit);

            // All pairs in this group saw the same set of live objects.
            foreach (var contact in group)
            {
                if (losses.Rockets.TryAdd(contact.Rocket, first))
                    losses.Events.Add(Impact(first) with { RocketId = contact.Rocket });
                if (losses.Ships.TryAdd(contact.Ship, first))
                    losses.Events.Add(Impact(first) with { ShipId = contact.Ship });
            }
        }
        return losses;
    }

    private static bool AlreadyLost(Contact contact, CollisionLosses losses) =>
        losses.Rockets.ContainsKey(contact.Rocket) || losses.Ships.ContainsKey(contact.Ship);

    private static BattleEvent Impact(double time) => new(BattleEventKind.ObjectsDestroyed)
    {
        ContactFraction = time,
        Cause = DestructionCause.RocketImpact
    };
}
