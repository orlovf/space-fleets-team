using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public enum BattleEventKind
{
    OrderRejected, ShipTurned, MovementStarted, MovementRejected, ObjectsMoved, ShipFired, ObjectsDestroyed
}

public enum DestructionCause { RocketImpact }

public sealed record BattleEvent(BattleEventKind Kind, ShipId? ShipId = null, PlayerId? PlayerId = null,
    Guid? OrderId = null, OrderRejectionReason? Reason = null)
{
    public RocketId? RocketId { get; init; }
    public double? ContactFraction { get; init; }
    public DestructionCause? Cause { get; init; }
}

public sealed record BattleSnapshot(BattleId BattleId, int Tick, ImmutableArray<ShipSnapshot> Ships)
{
    public ImmutableArray<BattleEvent> Events { get; init; } = [];
    public ImmutableArray<RocketSnapshot> Rockets { get; init; } = [];
    public ImmutableArray<RocketPath> RocketPaths { get; init; } = [];

    public bool Equals(BattleSnapshot? other) =>
        other is not null &&
        BattleId == other.BattleId &&
        Tick == other.Tick &&
        Ships.ContentEquals(other.Ships) &&
        Rockets.ContentEquals(other.Rockets) &&
        RocketPaths.ContentEquals(other.RocketPaths) &&
        Events.ContentEquals(other.Events);

    public override int GetHashCode() =>
        HashCode.Combine(BattleId, Tick, Ships.GetContentHashCode(), Events.GetContentHashCode(),
            Rockets.GetContentHashCode(), RocketPaths.GetContentHashCode());
}
