using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleWorldGeometryTests
{
    [Fact]
    public void DefaultFormationMirrorsSixActiveShipsWithDistinctFleetLocalNumbers()
    {
        var battle = CreateBattle();
        var world = BattleWorld.Create(battle, new BattleSetupOptions());
        Assert.Equal(battle.BattleId, world.BattleId);
        Assert.Equal(1000d, world.Options.Width);
        Assert.Equal(600d, world.Options.Height);
        Assert.Equal(Formation.Mirror, world.Options.Formation);
        Assert.Equal(6, world.Ships.Length);

        var ids = new HashSet<ShipId>();
        for (var index = 0; index < world.Ships.Length; index++)
        {
            var ship = world.Ships[index];
            var side = index / 3;
            var number = index % 3 + 1;
            var owner = battle.Participants[side];
            Assert.True(ids.Add(ship.Id));
            Assert.Equal(owner.FleetId, ship.Id.FleetId);
            Assert.Equal(number, ship.Id.Number);
            Assert.Equal(owner.PlayerId, ship.PlayerId);
            Assert.Equal(side == 0 ? 150d : 850d, ship.X);
            Assert.Equal(150d * number, ship.Y);
            Assert.Equal(side == 0 ? 0d : 180d, ship.HeadingDegrees);
            Assert.Equal(0d, ship.Speed);
            Assert.Equal(20d, ship.Radius);
            Assert.True(ship.IsActive);
            Assert.Equal(100, ship.Fuel);
        }
    }

    [Fact]
    public void CustomFormationCentersOneShipPerFleetAtTheConfiguredSpeed()
    {
        var options = new BattleSetupOptions(Width: 600, Height: 400, ShipsPerFleet: 1,
            SideInset: 75, InitialSpeed: 2.5, ShipRadius: 12);
        var world = BattleWorld.Create(CreateBattle(), options);
        Assert.Equal(options, world.Options);
        Assert.Equal(2, world.Ships.Length);
        Assert.Equal(75d, world.Ships[0].X);
        Assert.Equal(525d, world.Ships[1].X);
        Assert.All(world.Ships, ship =>
        {
            Assert.Equal(200d, ship.Y);
            Assert.Equal(2.5, ship.Speed);
            Assert.Equal(12d, ship.Radius);
        });
    }

    [Theory]
    [InlineData(1, 40)]
    [InlineData(2, 120)]
    public void TangentDisksMayTouchEachOtherAndTheFieldEdge(int count, double height)
    {
        var options = new BattleSetupOptions(Width: 80, Height: height, ShipsPerFleet: count, SideInset: 20);
        var ships = BattleWorld.Create(CreateBattle(), options).Ships;
        Assert.Equal(2 * count, ships.Length);
        for (var i = 0; i < ships.Length; i++)
        {
            var ship = ships[i];
            Assert.InRange(ship.X, ship.Radius, options.Width - ship.Radius);
            Assert.InRange(ship.Y, ship.Radius, options.Height - ship.Radius);
            for (var j = 0; j < i; j++)
            {
                var other = ships[j];
                var dx = ship.X - other.X;
                var dy = ship.Y - other.Y;
                Assert.True(Math.Sqrt(dx * dx + dy * dy) >= ship.Radius + other.Radius);
            }
        }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    [InlineData(-1d)]
    public void InvalidNumericSettingsAreRejected(double value)
    {
        Reject(new BattleSetupOptions(Width: value));
        Reject(new BattleSetupOptions(Height: value));
        Reject(new BattleSetupOptions(SideInset: value));
        Reject(new BattleSetupOptions(ShipRadius: value));
        Reject(new BattleSetupOptions(InitialSpeed: value));
    }

    [Fact]
    public void TenTangentRowsHaveExactCentersAndRejectEvenOneUlpOfOverlap()
    {
        var options = new BattleSetupOptions(Height: 440, ShipsPerFleet: 10, ShipRadius: 20);
        var world = BattleWorld.Create(CreateBattle(), options);
        Assert.Equal(20, world.Ships.Length);
        Assert.All(world.Ships, ship => Assert.Equal(40d * ship.Id.Number, ship.Y));
        Reject(options with { Height = Math.BitDecrement(440d) });
        Reject(options with { ShipRadius = Math.BitIncrement(20d) });
    }

    [Fact]
    public void ZeroDimensionsUnsupportedFormationAndInvalidFleetSizesAreRejected()
    {
        Reject(new BattleSetupOptions(Width: 0));
        Reject(new BattleSetupOptions(Height: 0));
        Reject(new BattleSetupOptions(ShipRadius: 0));
        Reject(new BattleSetupOptions(ShipsPerFleet: 0));
        Reject(new BattleSetupOptions(ShipsPerFleet: -1));
        Reject(new BattleSetupOptions(ShipsPerFleet: int.MaxValue));
        Reject(new BattleSetupOptions(Formation: (Formation)99));
    }

    [Fact]
    public void RejectsDisksOutsideTheFieldAndOverlapWithinOrBetweenFleets()
    {
        Reject(new BattleSetupOptions(SideInset: 19));
        // The right inset disappears when subtraction rounds back to the full width.
        Reject(new BattleSetupOptions(Width: double.MaxValue));
        Reject(new BattleSetupOptions(Height: 39, ShipsPerFleet: 1));
        Reject(new BattleSetupOptions(Height: 119, ShipsPerFleet: 2));
        Reject(new BattleSetupOptions(Width: 339, SideInset: 150));
    }

    private static void Reject(BattleSetupOptions options) =>
        Assert.ThrowsAny<ArgumentException>(() => BattleWorld.Create(CreateBattle(), options));
}
