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
        Finite(radius * radius);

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
        var first = OnSegment(from - target, relative, radius, error);
        if (first.HasValue)
            return split * first.Value;
        if (split == exit)
            return null;

        // The ship is stationary for the rest of the rocket's path.
        return split + (exit - split) * OnSegment(relative, to - wall, radius, error);
    }

    private static double CoordinateError(double from, double to, double target, double wall) =>
        Epsilon * Math.Max(Math.Max(Math.Abs(from), Math.Abs(to)),
            Math.Max(Math.Abs(target), Math.Abs(wall)));

    // Keep the low part of the second product when the two products nearly cancel.
    private static double DifferenceOfProducts(double x, double y, double z, double w)
    {
        var zw = z * w;
        return Finite(Math.FusedMultiplyAdd(x, y, -zw) + Math.FusedMultiplyAdd(-z, w, zw));
    }

    // Factor the larger square before adding the smaller one. In particular,
    // at a tangent (dx, R) this preserves dx² even when R² + dx² rounds to R².
    private static double Gap(Point p, double radius)
    {
        var major = Math.Max(Math.Abs(p.X), Math.Abs(p.Y));
        var minor = Math.Min(Math.Abs(p.X), Math.Abs(p.Y));
        return Finite(Math.FusedMultiplyAdd(major - radius, major + radius, minor * minor));
    }

    // Local time u runs from 0 to 1 on this common linear segment.
    private static double? OnSegment(Point p, Point end, double radius, Point error)
    {
        var v = end - p;
        var a = Finite(v.X * v.X + v.Y * v.Y);
        var gap = Gap(p, radius);
        if (gap <= 0)
            return 0;
        if (a == 0)
            return null;

        var discriminant = Discriminant(p, v, a, radius, error);
        if (discriminant < 0)
            return null;

        // Along the line, -dot(p + u*v, v) decreases by a per unit time.
        // Contact is possible only inside [-sqrt(D), sqrt(D)]. Evaluate both
        // endpoints directly so a tangency beyond the segment cannot round into it.
        var startProjection = DifferenceOfProducts(-p.X, v.X, p.Y, v.Y);
        var endProjection = DifferenceOfProducts(-end.X, v.X, end.Y, v.Y);
        var half = Math.Sqrt(discriminant);
        // An axial tangent needs no allowance: the sign is that of a single
        // coordinate. For oblique projections allow for rounded input coordinates.
        var rounding = half == 0 && (v.X == 0 || v.Y == 0)
            ? 0 : 0.5 * (Math.Abs(v.X) * error.X + Math.Abs(v.Y) * error.Y);
        if (startProjection < -half - rounding)
            return null;
        if (endProjection > half + rounding)
        {
            // A rounded discriminant can hide a shallow crossing. An endpoint
            // inside the circle proves entry; reconstruct D from that endpoint.
            var endGap = Gap(end, radius);
            if (endGap > 0)
                return null;
            half = Math.Sqrt(Finite(Math.FusedMultiplyAdd(-a, endGap, endProjection * endProjection)));
        }
        if (startProjection <= half)
            return 0;

        // A tangent has a double root at the closest point. For a crossing,
        // rationalize the entry root to avoid cancellation near the start.
        var u = half == 0 ? startProjection / a : gap / Finite(startProjection + half);
        return Math.Clamp(Finite(u), 0, 1);
    }

    private static double Discriminant(Point p, Point v, double a, double radius, Point error)
    {
        if (v.X == 0 || v.Y == 0)
        {
            // The perpendicular distance is already a coordinate. Preserve even
            // a one-ULP difference from the radius without squaring it first.
            var d = Math.Abs(v.X == 0 ? p.X : p.Y);
            return Finite(a * ((radius - d) * (radius + d)));
        }

        var cross = DifferenceOfProducts(p.X, v.Y, p.Y, v.X);
        var scale = a * (radius * radius);
        var discriminant = DifferenceOfProducts(a, radius * radius, cross, cross);
        // Only the projection onto the normal affects the miss distance.
        var crossError = Math.Abs(v.Y) * error.X + Math.Abs(v.X) * error.Y;
        var uncertainty = Finite(Roundoff * scale + 2 * Math.Abs(cross) * crossError);
        return Math.Abs(discriminant) <= uncertainty ? 0 : discriminant;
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
