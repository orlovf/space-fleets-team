using System;

namespace SpaceFleets.BattleEngine;

internal interface IPathRecorder
{
    double EndFraction { set; }
    MotionRun Run { get; set; }
}

internal readonly record struct MotionPoint(double X, double Y, double Heading, double Speed, double Seconds);

internal readonly record struct MotionRun(double OriginX, double OriginY, int Steps, MotionPoint End);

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

        var recorder = target as IPathRecorder;
        var run = recorder?.Run ?? default;
        var start = new MotionPoint(x, y, heading, speed, seconds);
        // A turn, a speed change or a displacement by another command starts a new straight run.
        if (run.End != start)
            run = new MotionRun(x, y, 0, start);

        var path = LinearPath.Trace(run, width, height, radius);
        target.X = path.X;
        target.Y = path.Y;
        if (recorder is not null)
        {
            recorder.EndFraction = path.Fraction;
            recorder.Run = path.TouchedBoundary ? default :
                run with { Steps = run.Steps + 1, End = start with { X = path.X, Y = path.Y } };
        }
        if (path.TouchedBoundary)
            target.Speed = 0;
        return true;
    }

    private static bool Inside(double position, double size, double radius) =>
        double.IsFinite(size) && position >= radius && position <= size - radius;
}
