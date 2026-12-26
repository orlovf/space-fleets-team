using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal static class ContactTime
{
    // Floating-point roundoff only. The simultaneous-loss window is a separate rule.
    private static readonly double Epsilon = Math.BitIncrement(1d) - 1d;
    private static readonly double Roundoff = 32 * Epsilon;

    internal static double? First(RocketPath rocket, ShipPath ship)
    {
        var exit = Fraction(rocket.EndFraction);
        var stop = Fraction(ship.EndFraction);
        var split = Math.Min(exit, stop);
        var radius = rocket.Start.Radius + ship.Start.Radius;
        var radiusSquared = Finite(radius * radius);

        var from = new Point(rocket.Start.X, rocket.Start.Y);
        var to = new Point(rocket.End.X, rocket.End.Y);
        var target = new Point(ship.Start.X, ship.Start.Y);
        var wall = new Point(ship.End.X, ship.End.Y);
        // Keep the two coordinate uncertainties separate. A translation along the
        // flight direction must not widen the collision radius across the path.
        // Limit the first-order estimate so the omitted squared error stays
        // within one relative rounding unit of the squared contact radius.
        var bound = Math.Sqrt(Epsilon) * radius;
        var error = new Point(
            Math.Min(bound, CoordinateError(from.X, to.X, target.X, wall.X)),
            Math.Min(bound, CoordinateError(from.Y, to.Y, target.Y, wall.Y)));
        var relative = from.At(to, split, exit) - target.At(wall, split, stop);
        var first = OnSegment(from - target, relative, radiusSquared, error);
        if (first.HasValue)
            return split * first.Value;
        if (split == exit)
            return null;

        // The ship is stationary for the rest of the rocket's path.
        return split + (exit - split) * OnSegment(relative, to - wall, radiusSquared, error);
    }

    private static double CoordinateError(double from, double to, double target, double wall) =>
        Epsilon * Math.Max(Math.Max(Math.Abs(from), Math.Abs(to)),
            Math.Max(Math.Abs(target), Math.Abs(wall)));

    // First-order error of x² + y² at the tested point.
    private static double DistanceTolerance(Point p, Point error, double radiusSquared) =>
        Finite(Roundoff * radiusSquared + 2 * (Math.Abs(p.X) * error.X + Math.Abs(p.Y) * error.Y));

    // Local time u runs from 0 to 1 on this common linear segment.
    private static double? OnSegment(Point p, Point end, double radiusSquared, Point error)
    {
        var v = end - p;
        var a = Finite(v.X * v.X + v.Y * v.Y);
        var c = Finite(p.X * p.X + p.Y * p.Y) - radiusSquared;
        if (c <= DistanceTolerance(p, error, radiusSquared))
            return 0;
        var approach = -Finite(p.X * v.X + p.Y * v.Y);
        if (approach <= 0)
            return null;

        // The reduced discriminant a*r² - cross(p,v)² avoids subtracting two
        // large longitudinal terms when a fast rocket just grazes a target.
        var cross = p.X * v.Y - p.Y * v.X;
        var scale = a * radiusSquared;
        var discriminant = Finite(scale - cross * cross);
        // Only the projection onto the normal (v.Y, -v.X) affects the miss distance.
        var crossError = Math.Abs(v.Y) * error.X + Math.Abs(v.X) * error.Y;
        var uncertainty = Finite(Roundoff * scale + 2 * Math.Abs(cross) * crossError);
        if (discriminant < -uncertainty)
            return null;
        if (discriminant <= uncertainty)
            discriminant = 0;

        // Rationalize the smaller root to preserve contacts close to u = 0.
        var u = Finite(c / Finite(approach + Math.Sqrt(discriminant)));
        if (u <= 1)
            return u;
        return Finite(end.X * end.X + end.Y * end.Y) - radiusSquared <= DistanceTolerance(end, error, radiusSquared)
            ? 1 : null;
    }

    private static double Fraction(double value) => value is >= 0 and <= 1
        ? value : throw new ArithmeticException("Invalid path duration.");

    private static double Finite(double value) => double.IsFinite(value)
        ? value : throw new ArithmeticException("Non-finite contact geometry.");

    private readonly record struct Point(double X, double Y)
    {
        public static Point operator -(Point a, Point b) => new(a.X - b.X, a.Y - b.Y);

        internal Point At(Point end, double time, double duration)
        {
            if (time == duration)
                return end;
            var u = time / duration;
            return new Point(X + (end.X - X) * u, Y + (end.Y - Y) * u);
        }
    }
}
