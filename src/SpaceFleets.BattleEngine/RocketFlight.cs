using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal readonly record struct RocketFlight(RocketSnapshot Launch)
{
    internal RocketSnapshot Current { get; init; } = Launch;
    internal int CompletedTicks { get; init; }

    internal RocketPath Advance(BattleWorldSettings field, double seconds)
    {
        var path = FlightPath.Project(field, Current.X, Current.Y, Current.Radius,
            Launch.X, Launch.Y, Launch.HeadingDegrees, Launch.Speed * seconds * (CompletedTicks + 1));
        var end = Current with { X = path.EndX, Y = path.EndY };
        return new RocketPath(Current, end, path.EndFraction, path.EndFraction < 1);
    }
}
