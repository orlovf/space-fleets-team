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
    internal Dictionary<MeteorId, double> Meteors { get; } = new();
    internal List<BattleEvent> Events { get; } = new();
}

internal static class CollisionResolver
{
    private const double Simultaneous = 1e-9;
    private readonly record struct Contact(double Time, ShipId Ship, RocketId? Rocket = null, MeteorId? Meteor = null);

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
                    yield return new Contact(time, ship.Start.Id, Rocket: rocket.Start.Id);
            }
        }
    }

    private static IEnumerable<Contact> Candidates(IReadOnlyList<ShipPath> ships, IEnumerable<MeteorPath> meteors)
    {
        foreach (var meteor in meteors)
        {
            var flight = FlightPath.FromMeteor(meteor);
            foreach (var ship in ships)
            {
                if (ship.Start.IsActive && ContactTime.First(flight, ship) is double time)
                    yield return new Contact(time, ship.Start.Id, Meteor: meteor.Start.Id);
            }
        }
    }

    internal static CollisionLosses Resolve(IReadOnlyList<ShipPath> ships, IEnumerable<RocketPath> rockets) =>
        Resolve(ships, rockets, []);

    internal static CollisionLosses Resolve(IReadOnlyList<ShipPath> ships, IEnumerable<RocketPath> rockets,
        IEnumerable<MeteorPath> meteors)
    {
        var contacts = Candidates(ships, rockets).Concat(Candidates(ships, meteors))
            .OrderBy(c => c.Time)
            .ThenBy(c => c.Meteor.HasValue)
            .ThenBy(c => c.Rocket?.PlayerId.Value).ThenBy(c => c.Rocket?.OrderId)
            .ThenBy(c => c.Meteor?.Wave).ThenBy(c => c.Meteor?.Index)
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
                var impact = new BattleEvent(BattleEventKind.ObjectsDestroyed)
                {
                    ContactFraction = first,
                    Cause = contact.Rocket.HasValue ? DestructionCause.RocketImpact : DestructionCause.MeteorImpact
                };
                var destroyed = contact.Rocket is { } rocket
                    ? losses.Rockets.TryAdd(rocket, first)
                    : losses.Meteors.TryAdd(contact.Meteor!.Value, first);
                if (destroyed)
                    losses.Events.Add(impact with { RocketId = contact.Rocket, MeteorId = contact.Meteor });
                if (losses.Ships.TryAdd(contact.Ship, first))
                    losses.Events.Add(impact with { ShipId = contact.Ship });
            }
        }
        return losses;
    }

    private static bool AlreadyLost(Contact contact, CollisionLosses losses) =>
        losses.Ships.ContainsKey(contact.Ship) || (contact.Rocket is { } rocket
            ? losses.Rockets.ContainsKey(rocket)
            : losses.Meteors.ContainsKey(contact.Meteor!.Value));
}
