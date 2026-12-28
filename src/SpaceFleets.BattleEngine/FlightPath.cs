using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// End is already clipped. EndFraction is measured on the original tick timeline.
internal readonly record struct FlightPath(
    double StartX, double StartY, double EndX, double EndY, double Radius, double EndFraction)
{
    internal static FlightPath FromRocket(RocketPath path) =>
        new(path.Start.X, path.Start.Y, path.End.X, path.End.Y, path.Start.Radius, path.EndFraction);
}
