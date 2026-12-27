using System;

namespace SpaceFleets.BattleEngine;

internal readonly record struct LinearPath(double X, double Y, double Fraction, bool TouchedBoundary)
{
    internal static LinearPath Trace(MotionRun run, double width, double height, double inset)
    {
        var start = run.End;
        // SinCosPi keeps the perpendicular component exactly zero on the four axes.
        var (sin, cos) = double.SinCosPi(start.Heading / 180);
        var step = start.Speed * start.Seconds;
        var distance = start.Speed * (start.Seconds * (run.Steps + 1));
        if (run.Steps == 0 || !double.IsFinite(distance))
        {
            // A single validated step can still be finite when the total distance overflows.
            return Clip(start.X, start.Y, step * cos, step * sin, width, height, inset, step);
        }
        // Project from the origin, but measure wall contact within the current tick.
        var endX = run.OriginX + distance * cos;
        var endY = run.OriginY + distance * sin;
        // A long run must not widen the wall tolerance for this step.
        return Clip(start.X, start.Y, endX - start.X, endY - start.Y, width, height, inset, step);
    }

    internal static LinearPath Clip(double x, double y, double dx, double dy,
        double width, double height, double inset, double projectionDistance)
    {
        var right = width - inset;
        var top = height - inset;
        // The caller supplies the distance scale for the boundary check.
        var tolerance = projectionDistance * (8 * (Math.BitIncrement(1d) - 1d));
        var tx = ContactTime(x, dx, inset, right, tolerance);
        var ty = ContactTime(y, dy, inset, top, tolerance);
        var first = Math.Min(tx, ty);
        var fraction = Math.Min(1, first);

        // Use the same time on both axes. Clipping each coordinate separately would slide along a wall.
        return new LinearPath(
            Coordinate(x, dx, inset, right, tx, fraction),
            Coordinate(y, dy, inset, top, ty, fraction), fraction, first <= 1);
    }

    private static double ContactTime(double start, double delta, double min, double max, double tolerance)
    {
        var end = start + delta;
        // Decide exact end-of-tick contact before division loses precision near a large wall coordinate.
        if (delta > 0 && max - end <= tolerance)
            return end - max <= tolerance ? 1 : (max - start) / delta;
        if (delta < 0 && end - min <= tolerance)
            return min - end <= tolerance ? 1 : (min - start) / delta;
        return double.PositiveInfinity;
    }

    private static double Coordinate(double start, double delta, double min, double max, double contact, double fraction)
    {
        if (contact == fraction)
            return delta > 0 ? max : min;
        return Math.Clamp(start + delta * fraction, min, max);
    }
}
