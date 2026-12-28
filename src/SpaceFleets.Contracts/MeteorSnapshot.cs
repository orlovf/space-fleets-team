namespace SpaceFleets.Contracts;

public readonly record struct MeteorId(BattleId BattleId, int Wave, int Index);

public sealed record MeteorSnapshot(MeteorId Id, double X, double Y,
    double HeadingDegrees, double Speed, double Radius);

// Exited paths remain visible for the tick in which the center left the field.
public sealed record MeteorPath(MeteorSnapshot Start, MeteorSnapshot End, double EndFraction, bool Exited);
