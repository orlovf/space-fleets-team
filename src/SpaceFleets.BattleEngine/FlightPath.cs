using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// End is already clipped. EndFraction is measured on the original tick timeline.
internal readonly record struct FlightPath(
    double StartX, double StartY, double EndX, double EndY, double Radius, double EndFraction)
{
    // Project from launch, then clip only this tick. Exact endpoint contact keeps the body in play.
    internal static FlightPath Project(BattleWorldSettings field, double x, double y, double radius,
        double originX, double originY, double heading, double distance)
    {
        var (sin, cos) = double.SinCosPi(heading / 180);
        var endX = originX + distance * cos;
        var endY = originY + distance * sin;
        var path = LinearPath.Clip(x, y, endX - x, endY - y,
            field.Width, field.Height, inset: 0, projectionDistance: distance);
        return new FlightPath(x, y, path.X, path.Y, radius, path.Fraction);
    }

    // Straight down, the launch height and whole-step distance need no angular tolerance.
    internal static FlightPath ProjectDown(double x, double y, double radius, double originY,
        double step, int completedTicks, out bool exited)
    {
        var endY = originY - step * (completedTicks + 1);
        exited = endY < 0;
        return new FlightPath(x, y, x, Math.Max(0, endY), radius, exited ? y / step : 1);
    }

    internal static FlightPath FromRocket(RocketPath path) =>
        new(path.Start.X, path.Start.Y, path.End.X, path.End.Y, path.Start.Radius, path.EndFraction);

    internal static FlightPath FromMeteor(MeteorPath path) =>
        new(path.Start.X, path.Start.Y, path.End.X, path.End.Y, path.Start.Radius, path.EndFraction);
}
