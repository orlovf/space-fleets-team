using System;

namespace SpaceFleets.BattleEngine;

internal interface IPathRecorder
{
    double EndFraction { set; }
}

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

        var path = LinearPath.Trace(x, y, heading, distance, width, height, radius);
        target.X = path.X;
        target.Y = path.Y;
        if (target is IPathRecorder recorder)
            recorder.EndFraction = path.Fraction;
        if (path.TouchedBoundary)
            target.Speed = 0;
        return true;
    }

    private static bool Inside(double position, double size, double radius) =>
        double.IsFinite(size) && position >= radius && position <= size - radius;
}
