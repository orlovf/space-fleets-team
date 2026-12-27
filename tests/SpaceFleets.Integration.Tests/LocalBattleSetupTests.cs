using System;
using System.Collections.Generic;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class LocalBattleSetupTests
{
    [Fact]
    public void CatalogAndFactoryRequireTheExactPlayableProfile()
    {
        var catalog = LocalBattleSetup.Profiles;
        var basic = LocalBattleSetup.Basic;
        var fuel = LocalBattleSetup.Fuel;
        Assert.Contains(basic, BattleRules.Profiles);
        Assert.Contains(fuel, BattleRules.Profiles);
        Assert.Equal(BattleFlow.Free, basic);
        Assert.Equal(new RuleProfileKey("extended-fuel", 1), fuel.Key);
        Assert.Equal(fuel, catalog.SelectCommonProfile([basic.Key, fuel.Key], [fuel.Key]));
        var key = basic.Key;
        Assert.Equal(BattleFlow.Free, catalog.SelectCommonProfile([key], [key]));
        Assert.False(catalog.AreAcceptedProfilesValid([key, BattleFlow.Limited.Key]));
        Assert.Throws<ArgumentNullException>(() => LocalBattleSetup.CreateFactory(null!));

        var battle = new BattleFlow().CreateBattle();
        var factory = LocalBattleSetup.CreateFactory(Bots(battle));
        Assert.Throws<NotSupportedException>(() => factory.Create(battle));
        var fuelWithBasicKey = BattleFlow.Limited with { Key = key };
        var unknownVersion = BattleFlow.Free with { Key = key with { Version = 3 } };
        Assert.Throws<NotSupportedException>(() => factory.Create(battle with { SelectedProfile = fuelWithBasicKey }));
        var forged = BattleFlow.Limited with { Key = fuel.Key };
        Assert.Throws<NotSupportedException>(() => factory.Create(battle with { SelectedProfile = forged }));
        Assert.Throws<NotSupportedException>(() => factory.Create(battle with { SelectedProfile = unknownVersion }));
        using var valid = factory.Create(battle with { SelectedProfile = BattleFlow.Free });
        Assert.Equal(BattleFlow.Free, valid.Resolve(WorldSetup.World).Battle.SelectedProfile);
    }

    [Fact]
    public void ALocalOverrideChangesOnlyOneFactoryInOneBattle()
    {
        var flow = new BattleFlow();
        var blocked = flow.CreateBattle(limited: false);
        var normal = flow.CreateBattle(3, limited: false);
        var factory = LocalBattleSetup.CreateFactory(Bots(blocked), (scope, battle) =>
        {
            if (battle.BattleId == blocked.BattleId)
                scope.Override(LocalBattleSetup.StartMove, () => _ => new Reject());
        });

        using var ordinary = factory.Create(normal);
        var rules = ordinary.Resolve(LocalBattleSetup.Rules);
        var commands = rules.Commands;
        using (var restricted = factory.Create(blocked))
        {
            var restrictedRules = restricted.Resolve(LocalBattleSetup.Rules);
            Assert.NotSame(rules, restrictedRules);
            var other = restrictedRules.Commands;
            Assert.NotSame(commands, other);
            Assert.NotSame(ordinary.Resolve(LocalBattleSetup.Fire), restricted.Resolve(LocalBattleSetup.Fire));
            var target = new Body();
            Assert.False(other.StartMove(target).Execute());
            Assert.Equal(0, target.Speed);
            Assert.True(other.Turn(target, 90).Execute());
            Assert.Equal(90, target.HeadingDegrees);
        }

        var body = new Body();
        Assert.Same(commands, ordinary.Resolve(LocalBattleSetup.Commands));
        Assert.True(commands.StartMove(body).Execute());
        Assert.True(commands.Turn(body, 90).Execute());
        var field = BattleReadyMapper.FromWorld(ordinary.Resolve(WorldSetup.World)).Settings;
        Assert.True(commands.Move(body, field).Execute());
        Assert.Equal(105, body.Y);
        var id = new RocketId(normal.BattleId, normal.Participants[0].PlayerId, Guid.NewGuid());
        Assert.True(commands.Fire(body, id).Execute());
        Assert.Equal(id, Assert.IsType<RocketSnapshot>(body.Launched).Id);
    }

    [Fact]
    public void RulesAreBuiltOnceFromTheFinalOverrideLayer()
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var factory = LocalBattleSetup.CreateFactory(Bots(battle), (scope, _) =>
            scope.Override(LocalBattleSetup.StartMove, () => throw new InvalidOperationException("Superseded")));
        var builds = 0;
        using var scope = factory.Create(battle, final => final.Override(LocalBattleSetup.StartMove, () =>
        {
            builds++;
            return _ => new Reject();
        }));

        Assert.Equal(1, builds);
        var rules = scope.Resolve(LocalBattleSetup.Rules);
        Assert.Equal(battle.SelectedProfile, rules.Profile);
        Assert.Same(rules, scope.Resolve(LocalBattleSetup.Rules));
        Assert.Same(scope.Resolve(LocalBattleSetup.Commands), rules.Commands);
        Assert.False(rules.Commands.StartMove(new Body()).Execute());
        Assert.Equal(1, builds);
    }

    [Fact]
    public void ConflictingRuleOverridesReleaseOwnedResourcesBeforeReturning()
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var resource = new Resource();
        var factory = LocalBattleSetup.CreateFactory(Bots(battle), (scope, _) => scope.Own(resource));

        var error = Assert.Throws<InvalidOperationException>(() => factory.Create(battle, scope =>
        {
            scope.Override(LocalBattleSetup.Rules, () => BattleRules.Build(battle.SelectedProfile, new MotionCommands()));
            scope.Override(LocalBattleSetup.Rules, () => BattleRules.Build(battle.SelectedProfile, new MotionCommands()));
        }));
        Assert.Equal($"Conflicting overrides for '{LocalBattleSetup.Rules.Name}'.", error.Message);
        Assert.Equal(1, resource.Disposals);
    }

    private sealed class Resource : IDisposable
    {
        public int Disposals { get; private set; }
        public void Dispose() => Disposals++;
    }

    private static BotCatalog Bots(BattleCreated battle) => new(new Dictionary<BotRef, Func<IBattleBot>>
    {
        [battle.Participants[0].Bot] = () => new LocalTestBot(),
        [battle.Participants[1].Bot] = () => new LocalTestBot()
    });

    private sealed class Reject : ICommand
    {
        public bool Execute() => false;
    }

    private sealed class Body : IDrive, IRotatable, IMovable, IWeapon
    {
        public double X { get; set; } = 100;
        public double Y { get; set; } = 100;
        public double Speed { get; set; }
        public double HeadingDegrees { get; set; }
        public double Radius => 10;
        public ShipId ShooterId => default;
        public RocketSnapshot? Launched { get; private set; }
        public void Launch(RocketSnapshot rocket) => Launched = rocket;
    }
}
