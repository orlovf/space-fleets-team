using System;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class BattleRulesTests
{
    [Fact]
    public void CatalogRejectsUnimplementedRulesEvenWithTheBaseKey()
    {
        var basic = Assert.Single(BattleRules.Profiles);
        Assert.Equal(MotionCommands.BasicProfile, basic);
        var extension = new RuleDefinition("fuel", 1, [new RuleParameter("capacity", "100", "units")]);
        foreach (var profile in new[]
        {
            basic with { Rules = [extension] },
            basic with { Rules = [extension, extension] },
            basic with { Rules = default },
            basic with { FleetCount = 3 },
            basic with { MaxTicks = 1201 },
            basic with { Key = new RuleProfileKey("Basic", 2) }
        })
        {
            Assert.False(BattleRules.Supports(profile));
            Assert.Throws<NotSupportedException>(() => BattleRules.Build(profile, new MotionCommands()));
        }
    }

    [Fact]
    public void CanonicalConsentPreservesRuleVersionsUnitsAndParameterText()
    {
        var capacity = new RuleParameter("capacity", "100", "units");
        var cost = new RuleParameter("cost", "1", "units");
        var fuel = new RuleDefinition("fuel", 1, [cost, capacity]);
        var other = new RuleDefinition("Z", 1, []);
        var original = MotionCommands.BasicProfile with { Rules = [fuel, other] };
        RuleProfile Ordered(RuleParameter value) =>
            original with { Rules = [other, fuel with { Parameters = [value, cost] }] };

        var sorted = original.Canonicalize();
        Assert.Equal(Ordered(capacity), sorted);
        Assert.Same(cost, original.Rules[0].Parameters[0]);
        Assert.NotEqual(Ordered(capacity with { Value = "0100" }), sorted);
        Assert.NotEqual(Ordered(capacity with { Unit = "kg" }), sorted);
        Assert.NotEqual((original with { Rules = [other, fuel with { Version = 2 }] }).Canonicalize(), sorted);
        var extra = fuel with { Parameters = [cost, capacity, new RuleParameter("bonus", "1", "units")] };
        var altered = original with { Rules = [extra, other] };
        Assert.NotEqual(sorted, altered.Canonicalize());
        Assert.False(BattleRules.Supports(altered));
        Assert.False(BattleRules.Supports(sorted));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InvalidSettingsOrUnexpectedTankBlockBothEntrancesAndReplay(bool tank)
    {
        var ready = BattleStateTests.CreateReady();
        ready = tank
            ? ready with { Ships = [ready.Ships[0], ready.Ships[1] with { Fuel = 0 }] }
            : ready with { Settings = ready.Settings with { Width = double.NaN } };
        var state = new BattleState(ready, new MotionCommands());
        Assert.Throws<NotSupportedException>(() => state.Orders.OpenTick(1));
        Assert.Throws<NotSupportedException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready));
    }
}
