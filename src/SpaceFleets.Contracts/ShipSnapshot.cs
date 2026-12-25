namespace SpaceFleets.Contracts;

public sealed record ShipSnapshot(ShipId Id, PlayerId PlayerId, double X, double Y,
    double HeadingDegrees, double Speed, double Radius, bool IsActive, int? Fuel);
