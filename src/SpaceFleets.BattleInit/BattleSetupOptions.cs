using System;

namespace SpaceFleets.BattleInit;

public enum Formation { Mirror }

public sealed record BattleSetupOptions(
    double Width = 1000,
    double Height = 600,
    int ShipsPerFleet = 3,
    Formation Formation = Formation.Mirror,
    double SideInset = 150,
    double InitialSpeed = 0,
    double ShipRadius = 20,
    int Seed = 0)
{
    internal void Validate()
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

    internal double Row(int number) => RowStep * number;

    private static void RequirePositive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(name);
    }
}
