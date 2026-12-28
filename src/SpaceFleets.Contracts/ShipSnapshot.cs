namespace SpaceFleets.Contracts;

public sealed record ShipSnapshot(ShipId Id, PlayerId PlayerId, double X, double Y,
    double HeadingDegrees, double Speed, double Radius, bool IsActive, int? Fuel)
{
    // Null means unlimited ammunition. Zero means the magazine is empty.
    public int? Missiles { get; init; }
}
