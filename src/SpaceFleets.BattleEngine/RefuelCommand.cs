using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal interface IFuelSource
{
    int Stock { get; set; }
}

internal sealed class TankerAdapter(TankerSnapshot tanker) : IFuelSource
{
    public int Stock { get; set; } = tanker.Stock;
    internal TankerSnapshot Snapshot() => tanker with { Stock = Stock };
}

// Both ports are local to one request. MotionStep publishes them together on success.
internal sealed class RefuelCommand(IFuelTank tank, IFuelSource source, double distance,
    int capacity, RefuelSettings settings) : ICommand
{
    public OrderRejectionReason RejectionReason { get; private set; }
    internal int Transferred { get; private set; }

    public bool Execute()
    {
        if (!(distance <= settings.Range))
            return Reject(OrderRejectionReason.OutOfRange);
        if (tank.Remaining >= capacity)
            return Reject(OrderRejectionReason.TankFull);
        if (source.Stock <= 0)
            return Reject(OrderRejectionReason.TankerEmpty);

        Transferred = Math.Min(capacity - tank.Remaining, Math.Min(settings.Transfer, source.Stock));
        tank.Remaining += Transferred;
        source.Stock -= Transferred;
        return true;
    }

    private bool Reject(OrderRejectionReason reason)
    {
        RejectionReason = reason;
        return false;
    }
}
