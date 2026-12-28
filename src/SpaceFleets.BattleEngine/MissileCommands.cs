using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal interface IMagazine
{
    int Remaining { get; set; }
}

// Pending launch and magazine belong to one attempt. Only the weapon is exposed to Fire.
internal sealed class FireContext(ShipSnapshot ship, RocketId id) : IMagazine
{
    internal ShipWeaponAdapter Weapon { get; } = new(ship);
    internal RocketId Id => id;
    private int? missiles = ship.Missiles;
    int IMagazine.Remaining { get => missiles!.Value; set => missiles = value; }

    internal ShipSnapshot Snapshot() => ship with { Missiles = missiles };
}

internal sealed class CheckMissilesCommand(IMagazine magazine) : ICommand
{
    public bool Execute() => magazine.Remaining > 0;
    public OrderRejectionReason RejectionReason => OrderRejectionReason.NoMissiles;
}

internal sealed class DebitMissileCommand(IMagazine magazine) : ICommand
{
    public bool Execute()
    {
        magazine.Remaining--;
        return true;
    }
}
