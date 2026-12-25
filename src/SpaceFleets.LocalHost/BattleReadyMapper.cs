using System;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;

namespace SpaceFleets.LocalHost;

public static class BattleReadyMapper
{
    public static BattleReady FromWorld(BattleWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        var options = world.Options;
        var settings = new BattleWorldSettings(options.Width, options.Height, options.ShipsPerFleet,
            options.Formation, options.SideInset, options.InitialSpeed, options.ShipRadius, options.Seed);
        return new BattleReady(world.Battle, settings, world.Ships);
    }
}
