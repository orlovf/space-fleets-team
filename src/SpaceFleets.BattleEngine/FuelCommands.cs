using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal interface IFuelTank
{
    int Remaining { get; set; }
}

internal sealed class CheckFuelCommand(IFuelTank tank, int cost) : ICommand
{
    public bool Execute() => tank.Remaining >= cost;
    public OrderRejectionReason RejectionReason => OrderRejectionReason.InsufficientFuel;
}

internal sealed class BurnFuelCommand(IFuelTank tank, int cost, Func<bool> displaced) : ICommand
{
    public bool Execute()
    {
        if (displaced())
            tank.Remaining -= cost;
        return true;
    }
}
