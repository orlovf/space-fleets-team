using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// Writes never reach the working array or a published snapshot directly.
internal sealed class ShipMotionAdapter(ShipSnapshot ship) : IRotatable, IDrive, IMovable, IPathRecorder
{
    public double EndFraction { get; set; } = 1;
    public MotionRun Run { get; set; }
    public double HeadingDegrees { get; set; } = ship.HeadingDegrees;
    public double Speed { get; set; } = ship.Speed;
    public double X { get; set; } = ship.X;
    public double Y { get; set; } = ship.Y;
    public double Radius => ship.Radius;

    internal ShipSnapshot Snapshot() => ship with { HeadingDegrees = HeadingDegrees, Speed = Speed, X = X, Y = Y };
}
