using System;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;

namespace SpaceFleets.LocalHost;

public static class BattleReadyMapper
{
    public static BattleReady FromWorld(BattleWorld world)
    {
        ArgumentNullException.ThrowIfNull(world);
        return new BattleReady(world.Battle, world.Options.ToSettings(), world.Ships) { Tanker = world.Tanker };
    }
}
