using System;

namespace SpaceFleets.BattleEngine;

public interface IMovable
{
    double X { get; set; }
    double Y { get; set; }
    double Speed { get; set; }
    double HeadingDegrees { get; }
    double Radius { get; }
}

public sealed class MoveCommand(IMovable target, double width, double height, double seconds) : ICommand
{
    public bool Execute()
    {
        var x = target.X;
        var y = target.Y;
        var radius = target.Radius;
        var heading = target.HeadingDegrees;
        var speed = target.Speed;
        var distance = speed * seconds;
        if (!(radius > 0) || !Inside(x, width, radius) || !Inside(y, height, radius) ||
            !(heading >= 0 && heading < 360) || !(seconds > 0) || speed < 0 || !double.IsFinite(distance))
            return false;

        // SinCosPi keeps the perpendicular component exactly zero on the four axes.
        var (sin, cos) = double.SinCosPi(heading / 180);
        var dx = distance * cos;
        var dy = distance * sin;
        var right = width - radius;
        var top = height - radius;
        // Bound projection roundoff by the step length, independent of the field size.
        var tolerance = distance * (8 * (Math.BitIncrement(1d) - 1d));
        var tx = ContactTime(x, dx, radius, right, tolerance);
        var ty = ContactTime(y, dy, radius, top, tolerance);
        var first = Math.Min(tx, ty);
        var fraction = Math.Min(1, first);

        // Use the same time on both axes. Clipping each coordinate separately would slide along a wall.
        target.X = Coordinate(x, dx, radius, right, tx, fraction);
        target.Y = Coordinate(y, dy, radius, top, ty, fraction);
        if (first <= 1)
            target.Speed = 0;
        return true;
    }

    private static bool Inside(double position, double size, double radius) =>
        double.IsFinite(size) && position >= radius && position <= size - radius;

    private static double ContactTime(double start, double delta, double min, double max, double tolerance)
    {
        var end = start + delta;
        if (delta > 0 && max - end <= tolerance)
            return Math.Min(1, (max - start) / delta);
        if (delta < 0 && end - min <= tolerance)
            return Math.Min(1, (min - start) / delta);
        return double.PositiveInfinity;
    }

    private static double Coordinate(double start, double delta, double min, double max, double contact, double fraction)
    {
        if (contact == fraction)
            return delta > 0 ? max : min;
        return Math.Clamp(start + delta * fraction, min, max);
    }
}
