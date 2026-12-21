using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleScopeProfileTests
{
    private delegate bool Command();
    private delegate Command MoveFactory(Ship ship);
    private static readonly Key<MoveFactory> MoveKey = new("Move");

    [Fact]
    public void SameKeyBuildsDifferentCommandsForTwoLiveBattles()
    {
        var factory = CreateFactory();
        var registry = new BattleInitializer(new BattleClock(), new TestSink(_ => { }));
        BattleScope Prepare(BattleCreated battle)
        {
            var id = registry.Accept(battle);
            Assert.Equal(ConnectionResult.Connected, registry.Connect(id, battle.Participants[0].PlayerId));
            Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[1].PlayerId));
            return registry.CreateScope(id, factory);
        }

        using var free = Prepare(UnlimitedBattle());
        var shipB = new Ship();
        using (var limited = Prepare(FuelBattle("3", "units")))
        {
            var shipA = new Ship();
            var move = limited.Resolve(MoveKey);
            Assert.False(move(shipA)());
            Assert.Equal(new[] { "CheckFuel" }, shipA.Trace);
            Assert.Equal(0, shipA.Position);
            Assert.Equal(0, shipA.Fuel);

            Assert.True(free.Resolve(MoveKey)(shipB)());
            Assert.Equal(new[] { "Move" }, shipB.Trace);
            Assert.Equal(1, shipB.Position);

            shipA.Trace.Clear();
            shipA.Fuel = 5;
            Assert.True(move(shipA)());
            Assert.Equal(new[] { "CheckFuel", "Move", "BurnFuel" }, shipA.Trace);
            Assert.Equal(1, shipA.Position);
            Assert.Equal(2, shipA.Fuel);
        }

        Assert.True(free.Resolve(MoveKey)(shipB)());
        Assert.Equal(2, shipB.Position);
        Assert.Equal(0, shipB.Fuel);
    }

    [Fact]
    public void WorldAndDemoMoveUseCapacityAndCostFromTheSameProfile()
    {
        var battle = FuelBattle("1", "units");
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [new BotRef("bot", "v1")] = () => new LocalTestBot()
        });
        using var scope = CreateFactory().Create(battle, s =>
        {
            bots.Register(s, battle);
            new WorldSetup().Register(s, battle);
        });
        var world = scope.Resolve(WorldSetup.World);
        Assert.All(world.Ships, ship => Assert.Equal(5, ship.Fuel));
        var probe = new Ship { Fuel = world.Ships[0].Fuel!.Value };
        Assert.True(scope.Resolve(MoveKey)(probe)());
        Assert.Equal(4, probe.Fuel);
        Assert.Equal(5, world.Ships[0].Fuel);
    }

    [Fact]
    public void LocalOverrideWinsOverTheProfileWithoutChangingOtherBattlesOrDefaults()
    {
        var factory = CreateFactory();
        using var existing = factory.Create(FuelBattle("1", "units"));
        using var custom = factory.Create(FuelBattle("1", "units"),
            scope => scope.Override(MoveKey, () => ship => () =>
            {
                ship.Trace.Add("Override");
                return true;
            }));
        var probe = new Ship();
        Assert.True(custom.Resolve(MoveKey)(probe)());
        Assert.Equal(new[] { "Override" }, probe.Trace);
        Assert.False(existing.Resolve(MoveKey)(new Ship())());

        using var later = factory.Create(FuelBattle("1", "units"));
        Assert.False(later.Resolve(MoveKey)(new Ship())());
        using var plain = factory.Create(UnlimitedBattle());
        var ship = new Ship();
        Assert.True(plain.Resolve(MoveKey)(ship)());
        Assert.Equal(new[] { "Move" }, ship.Trace);
    }

    [Theory]
    [InlineData("0", "units")]
    [InlineData("-1", "units")]
    [InlineData("invalid", "units")]
    [InlineData("1", "seconds")]
    public void RejectsInvalidFuelCostDuringComposition(string value, string unit)
    {
        var factory = CreateFactory();
        Assert.Throws<ArgumentException>(() => factory.Create(FuelBattle(value, unit)));
    }

    private static BattleScopeFactory CreateFactory() =>
        new((scope, _) => scope.Register(MoveKey, () => Move),
            new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>
            {
                [("fuel", 1)] = ConfigureFuel
            });

    private static void ConfigureFuel(BattleScope scope, RuleDefinition rule)
    {
        var parameter = rule.Parameters.SingleOrDefault(p => p.Name == "cost");
        if (parameter is not { Unit: "units" } ||
            !int.TryParse(parameter.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var cost) || cost <= 0)
            throw new ArgumentException("Expected a positive fuel cost in units.", nameof(rule));

        scope.Override(MoveKey, () => ship =>
        {
            var move = Move(ship);
            return () =>
            {
                ship.Trace.Add("CheckFuel");
                if (ship.Fuel < cost || !move())
                    return false;
                ship.Trace.Add("BurnFuel");
                ship.Fuel -= cost;
                return true;
            };
        });
    }

    private static Command Move(Ship ship) => () =>
    {
        ship.Trace.Add("Move");
        ship.Position++;
        return true;
    };

    private static BattleCreated FuelBattle(string cost, string unit) => BattleTestData.CreateBattle() with
    {
        SelectedProfile = new RuleProfile(new RuleProfileKey("limited", 1), 2, 1200,
            [new RuleDefinition("fuel", 1,
                [new RuleParameter("capacity", "5", "units"), new RuleParameter("cost", cost, unit)])])
    };

    private static BattleCreated UnlimitedBattle() => BattleTestData.CreateBattle() with
    {
        SelectedProfile = new RuleProfile(new RuleProfileKey("free", 1), 2, 1200, [])
    };

    private sealed class Ship
    {
        public int Position { get; set; }
        public int Fuel { get; set; }
        public List<string> Trace { get; } = new();
    }
}
