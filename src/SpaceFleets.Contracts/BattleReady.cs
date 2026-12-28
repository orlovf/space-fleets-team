using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public enum Formation { Mirror }

public sealed record BattleWorldSettings(double Width, double Height, int ShipsPerFleet,
    Formation Formation, double SideInset, double InitialSpeed, double ShipRadius, int Seed)
{
    public void Validate()
    {
        if (Formation != Formation.Mirror)
            throw new ArgumentException("Unsupported formation.", nameof(Formation));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(ShipsPerFleet);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ShipsPerFleet, Array.MaxLength / 2);
        RequirePositive(Width, nameof(Width));
        RequirePositive(Height, nameof(Height));
        RequirePositive(ShipRadius, nameof(ShipRadius));
        RequirePositive(SideInset, nameof(SideInset));
        if (!double.IsFinite(InitialSpeed) || InitialSpeed < 0)
            throw new ArgumentOutOfRangeException(nameof(InitialSpeed));

        var right = Width - SideInset;
        if (SideInset < ShipRadius || Width - right < ShipRadius || right - SideInset < 2 * ShipRadius)
            throw new ArgumentException("The fleets overlap or extend beyond the field.", nameof(SideInset));

        // In a mirrored formation only adjacent rows and opposite columns can be closest.
        if (Math.Min(RowStep, Height - Row(ShipsPerFleet)) < ShipRadius)
            throw new ArgumentException("A row extends beyond the field.", nameof(Height));
        // Check the actual centers too, since multiplying the step can round a coordinate.
        var previous = RowStep;
        for (var number = 2; number <= ShipsPerFleet; number++)
        {
            var y = Row(number);
            if (y - previous < 2 * ShipRadius)
                throw new ArgumentException("Insufficient space between rows.", nameof(Height));
            previous = y;
        }
    }

    private double RowStep => Height / (ShipsPerFleet + 1);

    public double Row(int number) => RowStep * number;

    private static void RequirePositive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(name);
    }
}

// The prepared world precedes the first executable tick. Ships are in participant/number order.
public sealed record BattleReady(BattleCreated Battle, BattleWorldSettings Settings, ImmutableArray<ShipSnapshot> Ships)
{
    public const int StartTick = 0;
    public int InitialTick => StartTick;
    public TankerSnapshot? Tanker { get; init; }

    public bool Equals(BattleReady? other) =>
        other is not null &&
        Battle == other.Battle &&
        Settings == other.Settings &&
        Tanker == other.Tanker &&
        Ships.ContentEquals(other.Ships);

    public override int GetHashCode() => HashCode.Combine(Battle, Settings, Ships.GetContentHashCode(), Tanker);
}
