using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal readonly record struct MeteorFlight(MeteorSnapshot Launch)
{
    internal MeteorSnapshot Current { get; init; } = Launch;
    internal int CompletedTicks { get; init; }

    internal MeteorPath Advance()
    {
        var path = FlightPath.ProjectDown(Current.X, Current.Y, Current.Radius, Launch.Y,
            Launch.Speed * BattleState.TickSeconds, CompletedTicks, out var exited);
        var end = Current with { Y = path.EndY };
        return new MeteorPath(Current, end, path.EndFraction, exited);
    }
}
