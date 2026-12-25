using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

public interface IWeapon
{
    ShipId ShooterId { get; }
    double X { get; }
    double Y { get; }
    double HeadingDegrees { get; }
    void Launch(RocketSnapshot rocket);
}

internal sealed class ShipWeaponAdapter(ShipSnapshot ship) : IWeapon
{
    public ShipId ShooterId => ship.Id;
    public double X => ship.X;
    public double Y => ship.Y;
    public double HeadingDegrees => ship.HeadingDegrees;
    internal RocketSnapshot? Pending { get; private set; }

    public void Launch(RocketSnapshot rocket) => Pending = rocket;
}

public class RocketFactory
{
    public virtual RocketSnapshot? Create(RocketId id, IWeapon weapon) =>
        new(id, weapon.ShooterId, weapon.X, weapon.Y, weapon.HeadingDegrees, Speed: 250, Radius: 2);
}

public sealed class FireCommand(IWeapon weapon, RocketId id, RocketFactory factory) : ICommand
{
    public bool Execute()
    {
        var rocket = factory.Create(id, weapon);
        if (rocket is null)
            return false;
        weapon.Launch(rocket);
        return true;
    }
}
