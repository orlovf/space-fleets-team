using System;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

public sealed class BattleState
{
    private readonly MotionCommands commands;
    internal bool Advancing { get; private set; }

    public BattleState(BattleReady ready, MotionCommands? commands = null)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(ready.Battle);
        ArgumentNullException.ThrowIfNull(ready.Settings);
        ValidateRoster(ready);

        Ready = ready;
        this.commands = commands ?? new MotionCommands();
        InitialSnapshot = new BattleSnapshot(ready.Battle.BattleId, ready.InitialTick, ready.Ships);
        CurrentSnapshot = InitialSnapshot;
        // All elements are immutable. Replacing a ship affects only this battle's working array.
        Ships = ready.Ships.AsSpan().ToArray();
        Orders = new OrderInbox(this);
    }

    public BattleReady Ready { get; }
    public BattleSnapshot InitialSnapshot { get; }
    public BattleSnapshot CurrentSnapshot { get; private set; }
    public OrderInbox Orders { get; }
    internal ShipSnapshot[] Ships { get; private set; }

    public BattleSnapshot Advance(int expectedTick)
    {
        if (Advancing)
            throw new InvalidOperationException("Busy");
        if (expectedTick > 0 && expectedTick == CurrentSnapshot.Tick)
            return CurrentSnapshot;
        if (expectedTick != CurrentSnapshot.Tick + 1)
            throw new InvalidOperationException("Expected the next simulation tick.");

        var batch = Orders.TakeForStep(expectedTick);
        Advancing = true;
        try
        {
            var draft = (ShipSnapshot[])Ships.Clone();
            var events = new MotionStep(Ready, commands, draft).Execute(batch);
            var snapshot = new BattleSnapshot(Ready.Battle.BattleId, expectedTick, draft.ToImmutableArray())
            {
                Events = events
            };
            Ships = draft;
            CurrentSnapshot = snapshot;
            return snapshot;
        }
        catch
        {
            // A technical failure ends intake. Never replay partially executed commands.
            Orders.Abort();
            throw;
        }
        finally
        {
            Advancing = false;
        }
    }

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
