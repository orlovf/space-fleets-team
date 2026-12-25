using System;

namespace SpaceFleets.BattleEngine;

internal readonly record struct LinearPath(double X, double Y, double Fraction, bool TouchedBoundary)
{
    internal static LinearPath Trace(double x, double y, double heading, double distance,
        double width, double height, double inset)
    {
        // SinCosPi keeps the perpendicular component exactly zero on the four axes.
        var (sin, cos) = double.SinCosPi(heading / 180);
        return Clip(x, y, distance * cos, distance * sin, width, height, inset, distance);
    }

    internal static LinearPath Clip(double x, double y, double dx, double dy,
        double width, double height, double inset, double projectionDistance)
    {
        var right = width - inset;
        var top = height - inset;
        // Scale roundoff by the distance used to project the endpoint.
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
