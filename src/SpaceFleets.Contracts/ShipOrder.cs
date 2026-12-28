using System;

namespace SpaceFleets.Contracts;

public sealed record ShipOrder(BattleId BattleId, PlayerId PlayerId, FleetId FleetId, ShipId ShipId,
    Guid OrderId, int TargetTick, ShipAction Action);

// Stable identifiers. The order of execution belongs to the battle engine.
public enum ShipActionKind { Turn = 0, StartMove = 1, Fire = 2, Refuel = 3 }

public abstract record ShipAction
{
    // Keep the set of action data types closed to callers outside Contracts.
    internal abstract ShipActionKind ActionKind { get; }
    public ShipActionKind Kind => ActionKind;
}

public sealed record Turn(int DeltaDegrees) : ShipAction
{
    internal override ShipActionKind ActionKind => ShipActionKind.Turn;
}

public sealed record StartMove : ShipAction
{
    internal override ShipActionKind ActionKind => ShipActionKind.StartMove;
}

public sealed record Fire : ShipAction
{
    internal override ShipActionKind ActionKind => ShipActionKind.Fire;
}

public sealed record Refuel : ShipAction
{
    internal override ShipActionKind ActionKind => ShipActionKind.Refuel;
}
