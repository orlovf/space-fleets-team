using System;

namespace SpaceFleets.Contracts;

public readonly record struct RocketId(BattleId BattleId, PlayerId PlayerId, Guid OrderId);

public sealed record RocketSnapshot(RocketId Id, ShipId ShooterId, double X, double Y,
    double HeadingDegrees, double Speed, double Radius);

// EndFraction is measured from the beginning of the tick, including for a clipped path.
public sealed record RocketPath(RocketSnapshot Start, RocketSnapshot End, double EndFraction, bool Exited);
