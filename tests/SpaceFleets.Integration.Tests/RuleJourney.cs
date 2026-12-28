using System;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

// Real matchmaking and initialization shared by the F-05 scenarios. Each test owns its host and bots.
internal sealed class RuleJourney
{
    internal BattleFlow Clock { get; } = new();
    internal MatchmakingService Service { get; }
    internal BattleInitializer Initializer { get; }

    internal static void AssertFrame(BattleSnapshot expected, BattleSnapshot actual)
    {
        if (expected.Tick == BattleReady.StartTick)
        {
            Assert.Equal(expected, actual);
            return;
        }

        // The closed-form X uses integer steps. Projecting via elapsed seconds can differ by one ULP.
        var x = expected.Ships[0].X;
        var mover = actual.Ships[0];
        Assert.InRange(mover.X, Math.BitDecrement(x), Math.BitIncrement(x));
        Assert.Equal<RocketPath>(expected.RocketPaths, actual.RocketPaths);
        Assert.Equal<BattleEvent>(expected.Events, actual.Events);
        Assert.Equal(expected, actual with { Ships = actual.Ships.SetItem(0, mover with { X = x }) });
    }

    internal RuleJourney(BattleSetupOptions options)
    {
        Service = new MatchmakingService(Clock, LocalBattleSetup.Profiles);
        Initializer = new BattleInitializer(Clock, Service, options);
    }

    internal BattleCreated Match(RuleProfileKey key, int firstPlayer = 1)
    {
        var alternative = key == LocalBattleSetup.Basic.Key ? LocalBattleSetup.Fuel.Key : LocalBattleSetup.Basic.Key;
        var first = Clock.NewRequest(firstPlayer) with { AcceptedProfiles = [alternative, key] };
        var second = Clock.NewRequest(firstPlayer + 1) with { AcceptedProfiles = [key] };
        Assert.Equal(OperationStatus.Applied, Service.SubmitApplication(first));
        Assert.Equal(OperationStatus.Applied, Service.SubmitApplication(second));
        var group = Assert.IsType<GroupSnapshot>(Service.TryMatch(Clock));
        Assert.Equal(key, group.SelectedProfile.Key);
        Assert.Equal(OperationStatus.Applied, Service.Confirm(new(group.GroupId, first.PlayerId)));
        Assert.Equal(OperationStatus.Applied, Service.Confirm(new(group.GroupId, second.PlayerId)));
        var id = Assert.IsType<BattleId>(Service.GetGroup(group.GroupId)!.BattleId);
        var battle = Assert.IsType<BattleCreated>(Service.GetBattle(id));
        Assert.Equal(group.SelectedProfile, battle.SelectedProfile);
        Assert.Equal(BattleDeliveryStatus.Delivered, Service.DeliverBattle(id, Initializer).Status);
        Assert.Equal(battle, Initializer.GetBattle(id));
        Assert.Equal(ConnectionResult.Connected, Initializer.Connect(id, first.PlayerId));
        Assert.Equal(ConnectionResult.Started, Initializer.Connect(id, second.PlayerId));
        return battle;
    }
}
