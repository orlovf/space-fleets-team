using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

public sealed class BattleState
{
    public BattleState(BattleReady ready)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(ready.Battle);
        ArgumentNullException.ThrowIfNull(ready.Settings);
        ValidateRoster(ready);

        Ready = ready;
        InitialSnapshot = new BattleSnapshot(ready.Battle.BattleId, ready.InitialTick, ready.Ships);
        // All elements are immutable. Replacing a ship affects only this battle's working array.
        Ships = ready.Ships.AsSpan().ToArray();
        Orders = new OrderInbox(this);
    }

    public BattleReady Ready { get; }
    public BattleSnapshot InitialSnapshot { get; }
    public OrderInbox Orders { get; }
    internal ShipSnapshot[] Ships { get; }

    private static void ValidateRoster(BattleReady ready)
    {
        var sides = ready.Battle.Participants;
        var count = ready.Settings.ShipsPerFleet;
        if (ready.Battle.BattleId == default || sides.AsSpan().Length != 2 ||
            count <= 0 || ready.Ships.AsSpan().Length != 2L * count)
            throw new ArgumentException("Expected a battle with two complete fleets.", nameof(ready));

        var first = sides[0];
        var second = sides[1];
        if (first is null || second is null || first.PlayerId == second.PlayerId || first.FleetId == second.FleetId)
            throw new ArgumentException("Expected distinct players and fleets.", nameof(ready));

        for (var index = 0; index < ready.Ships.Length; index++)
        {
            var owner = sides[index / count];
            var ship = ready.Ships[index];
            if (ship is null || owner.PlayerId == default || owner.FleetId == default ||
                ship.PlayerId != owner.PlayerId || ship.Id != new ShipId(owner.FleetId, index % count + 1))
                throw new ArgumentException("Ship identity or order does not match the roster.", nameof(ready));
        }
    }
}
