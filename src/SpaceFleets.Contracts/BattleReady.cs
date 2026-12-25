using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public enum Formation { Mirror }

public sealed record BattleWorldSettings(double Width, double Height, int ShipsPerFleet,
    Formation Formation, double SideInset, double InitialSpeed, double ShipRadius, int Seed);

// The prepared world precedes the first executable tick. Ships are in participant/number order.
public sealed record BattleReady(BattleCreated Battle, BattleWorldSettings Settings, ImmutableArray<ShipSnapshot> Ships)
{
    public const int StartTick = 0;
    public int InitialTick => StartTick;

    public bool Equals(BattleReady? other) =>
        other is not null &&
        Battle == other.Battle &&
        Settings == other.Settings &&
        Ships.ContentEquals(other.Ships);

    public override int GetHashCode() => HashCode.Combine(Battle, Settings, Ships.GetContentHashCode());
}
