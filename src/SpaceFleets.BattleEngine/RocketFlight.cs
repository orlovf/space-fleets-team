using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal readonly record struct RocketFlight(RocketSnapshot Launch)
{
    internal RocketSnapshot Current { get; init; } = Launch;
    internal int CompletedTicks { get; init; }

    internal RocketPath Advance(BattleWorldSettings field, double seconds)
    {
        // Project from launch to avoid accumulating rounded positions. Clip only this tick's segment.
        var distance = Launch.Speed * seconds * (CompletedTicks + 1);
        var (sin, cos) = double.SinCosPi(Launch.HeadingDegrees / 180);
        var endX = Launch.X + distance * cos;
        var endY = Launch.Y + distance * sin;
        var path = LinearPath.Clip(Current.X, Current.Y, endX - Current.X, endY - Current.Y,
            field.Width, field.Height, inset: 0, projectionDistance: distance);
        var end = Current with { X = path.X, Y = path.Y };
        // A center on the boundary at tick end is still in play.
        return new RocketPath(Current, end, path.Fraction, path.Fraction < 1);
    }
}
