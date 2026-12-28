using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public enum BattleEventKind
{
    OrderRejected, ShipTurned, MovementStarted, MovementRejected, ObjectsMoved, ShipFired, ObjectsDestroyed,
    BattleContinues, WinnerDetermined, Draw, BattleEnded, ShipRefueled
}

public enum BattleStatus { Active, Finished }

public enum DestructionCause { RocketImpact }

public sealed record BattleEvent(BattleEventKind Kind, ShipId? ShipId = null, PlayerId? PlayerId = null,
    Guid? OrderId = null, OrderRejectionReason? Reason = null)
{
    public RocketId? RocketId { get; init; }
    public int? FuelTransferred { get; init; }
    public double? ContactFraction { get; init; }
    public DestructionCause? Cause { get; init; }
    public FleetId? WinnerFleetId { get; init; }
    public BattleResultReason? ResultReason { get; init; }
}

public sealed record BattleSnapshot(BattleId BattleId, int Tick, ImmutableArray<ShipSnapshot> Ships)
{
    public BattleResult? Result { get; init; }
    public TankerSnapshot? Tanker { get; init; }
    public BattleStatus Status => Result is null ? BattleStatus.Active : BattleStatus.Finished;
    public ImmutableArray<BattleEvent> Events { get; init; } = [];
    public ImmutableArray<RocketSnapshot> Rockets { get; init; } = [];
    public ImmutableArray<RocketPath> RocketPaths { get; init; } = [];

    public bool Equals(BattleSnapshot? other) =>
        other is not null &&
        BattleId == other.BattleId &&
        Tick == other.Tick &&
        Result == other.Result &&
        Tanker == other.Tanker &&
        Ships.ContentEquals(other.Ships) &&
        Rockets.ContentEquals(other.Rockets) &&
        RocketPaths.ContentEquals(other.RocketPaths) &&
        Events.ContentEquals(other.Events);

    public override int GetHashCode() =>
        HashCode.Combine(BattleId, Tick, Ships.GetContentHashCode(), Events.GetContentHashCode(),
            Rockets.GetContentHashCode(), RocketPaths.GetContentHashCode(), Result, Tanker);
}
