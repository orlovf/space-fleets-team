using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public sealed record BattleSnapshot(BattleId BattleId, int Tick, ImmutableArray<ShipSnapshot> Ships)
{
    public bool Equals(BattleSnapshot? other) =>
        other is not null &&
        BattleId == other.BattleId &&
        Tick == other.Tick &&
        Ships.ContentEquals(other.Ships);

    public override int GetHashCode() => HashCode.Combine(BattleId, Tick, Ships.GetContentHashCode());
}
