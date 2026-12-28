using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class MeteorProfileTests
{
    [Fact]
    public void MatchedFleetsLoseTheirLastShipsToTheSameWaveAndPublishOnlyOnce()
    {
        var clock = new BattleFlow();
        var service = new MatchmakingService(clock, LocalBattleSetup.Profiles);
        var key = LocalBattleSetup.FuelMeteorsMissilesRefuel.Key;
        var first = clock.NewRequest(1) with { AcceptedProfiles = [key] };
        var second = clock.NewRequest(2) with { AcceptedProfiles = [key] };
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(first));
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(second));
        var group = Assert.IsType<GroupSnapshot>(service.TryMatch(clock));
        Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, first.PlayerId)));
        Assert.Equal(OperationStatus.Applied, service.Confirm(new(group.GroupId, second.PlayerId)));
        var id = Assert.IsType<BattleId>(service.GetGroup(group.GroupId)!.BattleId);
        var battle = Assert.IsType<BattleCreated>(service.GetBattle(id));
        // The first wave descends directly above the stationary fleets at X=150 and X=850.
        var options = new BattleSetupOptions(ShipsPerFleet: 1, Seed: 2);
        var initializer = new BattleInitializer(clock, service, options);
        Assert.Equal(BattleDeliveryStatus.Delivered, service.DeliverBattle(id, initializer).Status);
        Assert.Equal(ConnectionResult.Connected, initializer.Connect(id, first.PlayerId));
        Assert.Equal(ConnectionResult.Started, initializer.Connect(id, second.PlayerId));
        var deliveries = 0;
        var host = new BattleHost(initializer, Factory(battle), message =>
        {
            deliveries++;
            return service.Terminate(message);
        }, clock);
        Assert.True(host.PrepareAndStart(id));
        var replay = BattleState.ForReplay(BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options)), clock);
        for (var tick = 1; tick <= 126; tick++)
            Assert.Equal(replay.Advance(tick), host.Advance(id, tick));
        var last = host.Advance(id, 126);
        Assert.Equal(BattleResultReason.MutualDestruction, last.Result!.Reason);
        Assert.Equal(4, last.Events.Count(e => e.Cause == DestructionCause.MeteorImpact));
        Assert.Empty(last.Meteors);
        Assert.Equal(300, last.Tanker!.Stock);
        Assert.Same(last, host.GetCompletion(id)!.Snapshot);
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 127));
        Assert.Equal(1, deliveries);
    }

    [Fact]
    public void AllSixMeteorProfilesRunTheSameWaveThroughScopeAndReplay()
    {
        var profiles = new Dictionary<string, RuleProfile>
        {
            ["meteors"] = LocalBattleSetup.Meteors,
            ["fuel-meteors"] = LocalBattleSetup.FuelMeteors,
            ["meteors-missiles"] = LocalBattleSetup.MeteorsMissiles,
            ["fuel-meteors-missiles"] = LocalBattleSetup.FuelMeteorsMissiles,
            ["fuel-meteors-refuel"] = LocalBattleSetup.FuelMeteorsRefuel,
            ["fuel-meteors-missiles-refuel"] = LocalBattleSetup.FuelMeteorsMissilesRefuel
        };
        Assert.Equal(12, BattleRules.Profiles.Length);
        foreach (var (name, profile) in profiles)
        {
            var key = new RuleProfileKey("extended-" + name, 1);
            Assert.Equal(key, profile.Key);
            Assert.Equal(name.Split('-'), profile.Rules.Select(r => r.RuleId));
            Assert.Equal(profile, LocalBattleSetup.Profiles.SelectCommonProfile([key], [key]));
            var reordered = profile with
            {
                Rules = [.. profile.Rules.Reverse().Select(r => r with { Parameters = [.. r.Parameters.Reverse()] })]
            };
            var battle = new BattleFlow().CreateBattle() with { SelectedProfile = reordered };
            using var scope = Factory(battle).Create(battle);
            var ready = BattleReadyMapper.FromWorld(scope.Resolve(WorldSetup.World));
            var rules = scope.Resolve(LocalBattleSetup.Rules);
            Assert.Equal(profile, rules.Profile);
            var state = BattleState.FromRules(ready, rules);
            var replay = BattleState.ForReplay(ready);
            for (var tick = 1; tick <= 100; tick++)
                Assert.Equal(replay.Advance(tick), state.Advance(tick));
            Assert.Equal(2, state.CurrentSnapshot.MeteorPaths.Length);
        }
    }

    [Fact]
    public void DirectBuildAcceptsReorderedParametersButRejectsMissingSettings()
    {
        var profile = LocalBattleSetup.Meteors;
        var rule = Assert.Single(profile.Rules);
        var reversed = rule with { Parameters = [.. rule.Parameters.Reverse()] };
        Assert.Equal(profile, BattleRules.Build(profile, new MotionCommands(), meteors: reversed).Profile);
        Assert.Throws<NotSupportedException>(() =>
            BattleRules.Build(profile, new MotionCommands(), meteors: rule with { Parameters = default }));
    }

    [Fact]
    public void MeteorSettingsCannotBeForgedOrInjectedIntoBasic()
    {
        var profile = LocalBattleSetup.Meteors;
        var rule = Assert.Single(profile.Rules);
        var forged = rule with
        {
            Parameters = [.. rule.Parameters.Select(p => p.Name == "period" ? p with { Value = "99" } : p)]
        };
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = profile };
        var factory = Factory(battle);
        var invalid = battle with { SelectedProfile = profile with { Rules = [forged] } };
        Assert.Throws<NotSupportedException>(() => factory.Create(invalid));
        Assert.Throws<NotSupportedException>(() => factory.Create(battle,
            scope => scope.Override(new Key<RuleDefinition>("rules.meteors"), () => forged)));
        Assert.Throws<NotSupportedException>(() => BattleRules.Build(LocalBattleSetup.Basic, new MotionCommands(), meteors: rule));
    }

    [Theory]
    [InlineData("meteors-refuel", false)]
    [InlineData("meteors-missiles-refuel", true)]
    public void MeteorProfilesCannotEnableRefuelWithoutFuel(string name, bool missiles)
    {
        var profile = missiles ? LocalBattleSetup.FuelMeteorsMissilesRefuel : LocalBattleSetup.FuelMeteorsRefuel;
        var invalid = profile with
        {
            Key = new RuleProfileKey("extended-" + name, 1),
            Rules = [.. profile.Rules.Where(r => r.RuleId != "fuel")]
        };
        Assert.False(LocalBattleSetup.Profiles.AreAcceptedProfilesValid([invalid.Key]));
        Assert.Throws<NotSupportedException>(() => BattleRules.Build(invalid, new MotionCommands()));
    }

    private static BattleScopeFactory Factory(BattleCreated battle) =>
        LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => new LocalTestBot(),
            [battle.Participants[1].Bot] = () => new LocalTestBot()
        }));
}
