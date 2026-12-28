using System;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleInit.Tests;

public sealed class TankerWorldTests
{
    private static readonly RuleDefinition Refuel = new("refuel", 1,
        [new RuleParameter("stock", "300", "units"), new RuleParameter("range", "100", "distance"),
            new RuleParameter("transfer", "30", "units")]);

    [Fact]
    public void NeutralTankerUsesFieldCenterWithoutChangingEitherFleet()
    {
        var battle = BattleTestData.CreateBattle();
        var options = new BattleSetupOptions(Width: 901, Height: 503);
        var original = BattleWorld.Create(battle, options);
        Assert.Null(original.Tanker);
        var profile = battle.SelectedProfile with { Rules = [Refuel, .. battle.SelectedProfile.Rules] };
        var world = BattleWorld.Create(battle with { SelectedProfile = profile }, options);
        Assert.Equal(new TankerSnapshot(450.5, 251.5, 300), world.Tanker);
        Assert.Equal(original.Ships.AsSpan(), world.Ships.AsSpan());
    }

    [Fact]
    public void RefuelRequiresExplicitFuelEvenInPreparation()
    {
        var battle = BattleTestData.CreateBattle();
        var profile = battle.SelectedProfile with { Rules = [Refuel] };
        Assert.Throws<ArgumentException>(() =>
            BattleWorld.Create(battle with { SelectedProfile = profile }, new BattleSetupOptions()));
    }
}
