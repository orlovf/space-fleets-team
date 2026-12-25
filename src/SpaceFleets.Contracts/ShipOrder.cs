using System;

namespace SpaceFleets.Contracts;

public sealed record ShipOrder(BattleId BattleId, PlayerId PlayerId, FleetId FleetId, ShipId ShipId,
    Guid OrderId, int TargetTick, ShipAction Action);

// The numeric order is the order of the command phases within a tick.
public enum ShipActionKind { Turn, StartMove, Fire }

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
