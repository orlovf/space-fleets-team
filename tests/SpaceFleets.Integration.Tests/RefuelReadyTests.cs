using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class RefuelReadyTests
{
    private static RuleProfile WithTanker() => LocalBattleSetup.Fuel with
    {
        Key = new RuleProfileKey("extended-fuel-refuel", 1),
        Rules = [.. LocalBattleSetup.Fuel.Rules, new RuleDefinition("refuel", 1,
            [new RuleParameter("stock", "300", "units"), new RuleParameter("range", "100", "distance"),
                new RuleParameter("transfer", "30", "units")])]
    };

    [Fact]
    public void TickZeroPreservesNeutralTankerAndDistinguishesAChangeInStockAlone()
    {
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = WithTanker() };
        var options = new BattleSetupOptions(Width: 843.5, Height: 499, ShipsPerFleet: 2);
        var world = BattleWorld.Create(battle, options);
        var ready = BattleReadyMapper.FromWorld(world);
        var initial = new BattleState(ready).InitialSnapshot;
        var expected = new TankerSnapshot(421.75, 249.5, 300);
        Assert.Equal(expected, world.Tanker);
        Assert.Equal(expected, ready.Tanker);
        Assert.Equal(expected, initial.Tanker);
        Assert.Equal(0, initial.Tick);
        Assert.Empty(initial.Events);
        Assert.Equal(4, initial.Ships.Length);
        Assert.All(initial.Ships, ship => Assert.Equal(100, ship.Fuel));

        var copy = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options));
        var same = new BattleState(copy).InitialSnapshot;
        Assert.Equal(ready, copy);
        Assert.Equal(ready.GetHashCode(), copy.GetHashCode());
        Assert.Equal(initial, same);
        Assert.Equal(initial.GetHashCode(), same.GetHashCode());
        var changed = expected with { Stock = 299 };
        Assert.NotEqual(ready, copy with { Tanker = changed });
        Assert.NotEqual(initial, same with { Tanker = changed });
        Assert.Equal(expected, initial.Tanker);
    }

    [Fact]
    public void AlteredRefuelRuleCannotExecuteOrLeakIntoAFuelBattle()
    {
        var flow = new BattleFlow();
        var supported = WithTanker();
        var rule = supported.Rules.Single(r => r.RuleId == "refuel");
        var forged = rule with
        {
            Parameters = [.. rule.Parameters.Select(p => p.Name == "transfer" ? p with { Value = "31" } : p)]
        };
        var profile = supported with { Rules = [.. LocalBattleSetup.Fuel.Rules, forged] };
        var battle = flow.CreateBattle() with { SelectedProfile = profile };
        var options = new BattleSetupOptions();
        var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options));
        var state = new BattleState(ready);
        Assert.True(BattleRules.Supports(supported));
        Assert.True(LocalBattleSetup.Profiles.AreAcceptedProfilesValid([profile.Key]));
        Assert.False(BattleRules.Supports(profile));
        Assert.False(BattleRules.Supports(supported with { Rules = [rule] }));
        Assert.False(LocalBattleSetup.Profiles.AreAcceptedProfilesValid([new RuleProfileKey("extended-refuel", 1)]));
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => new LocalTestBot(),
            [battle.Participants[1].Bot] = () => new LocalTestBot()
        });
        Assert.Throws<NotSupportedException>(() => LocalBattleSetup.CreateFactory(bots).Create(battle));
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready));
        Assert.Throws<NotSupportedException>(() => state.Orders.OpenTick(1));
        Assert.Throws<NotSupportedException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);

        var other = flow.CreateBattle(3) with { SelectedProfile = LocalBattleSetup.Fuel };
        var world = BattleWorld.Create(other, options);
        var fuel = BattleReadyMapper.FromWorld(world);
        Assert.Null(world.Tanker);
        Assert.Null(fuel.Tanker);
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(fuel with { Tanker = ready.Tanker }));
        var active = BattleState.ForReplay(fuel);
        Assert.Null(active.InitialSnapshot.Tanker);
        Assert.Null(active.Advance(1).Tanker);
        Assert.Equal(new TankerSnapshot(500, 300, 300), state.CurrentSnapshot.Tanker);
    }

    [Fact]
    public void ReplayRequiresTheExactInitialTankerForTheProfile()
    {
        var battle = new BattleFlow().CreateBattle() with { SelectedProfile = WithTanker() };
        var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, new BattleSetupOptions()));
        var tanker = Assert.IsType<TankerSnapshot>(ready.Tanker);
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready with { Tanker = null }));
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready with { Tanker = tanker with { Stock = 299 } }));
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready with { Tanker = tanker with { X = 501 } }));
    }
}
