using System;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class ContactTimeTests
{
    private static RocketPath Rocket(double x = 20, double y = 0, double exit = 1)
    {
        var start = new RocketSnapshot(default, default, 0, 0, 0, 200, 2);
        return new RocketPath(start, start with { X = x, Y = y }, exit, exit < 1);
    }

    private static ShipPath Ship(double x, double y = 0, double dx = 0, double dy = 0, double stop = 1)
    {
        var start = new ShipSnapshot(default, default, x, y, 0, 0, 1, true, null);
        return new ShipPath(start, start with { X = x + dx, Y = y + dy }, stop);
    }

    [Theory]
    [InlineData(0, 0, 0)]
    [InlineData(-3, 0, 0)]
    [InlineData(10, 0, 0.35)]
    [InlineData(10, 3, 0.5)]
    [InlineData(23, 0, 1)]
    [InlineData(20, -3, 1)]
    public void FirstContactIncludesBothEndpointsAndTangency(double x, double y, double expected) =>
        Assert.Equal(expected, ContactTime.First(Rocket(), Ship(x, y))!.Value, 13);

    [Theory]
    [InlineData(-4, 0)]
    [InlineData(10, 3.000000001)]
    [InlineData(23.000000001, 0)]
    public void RejectsMissesAndContactsOutsideTheSegment(double x, double y) =>
        Assert.Null(ContactTime.First(Rocket(), Ship(x, y)));

    [Fact]
    public void DiagonalTangencyIsDistinctFromANearMiss()
    {
        var path = Rocket(12, 16);
        Assert.Equal(0.5, ContactTime.First(path, Ship(3.6, 9.8))!.Value, 13);
        Assert.Null(ContactTime.First(path, Ship(3.6, 9.800000001)));
        Assert.True(ContactTime.First(path, Ship(3.6, 9.799999999)) < 0.5);
    }

    [Fact]
    public void DiagonalTangencySurvivesTranslationNearTheFarCorner()
    {
        var field = BattleStateTests.CreateReady().Settings with { Width = 1000, Height = 600 };
        var rocket = new RocketSnapshot(default, default, 850, 550, 45, 250, 2);
        var path = new RocketFlight(rocket).Advance(field, 0.1);
        var x = 850 + 9.5 / Math.Sqrt(2);
        var y = 550 + 15.5 / Math.Sqrt(2);
        Assert.Equal(0.5, ContactTime.First(path, Ship(x, y))!.Value, 12);
        Assert.Null(ContactTime.First(path, Ship(x, y + 1e-9)));
        Assert.True(ContactTime.First(path, Ship(x, y - 1e-9)) < 0.5);
    }

    [Fact]
    public void ContactAtTranslatedEndpointToleratesCoordinateRoundoff()
    {
        var start = new RocketSnapshot(default, default, 825, 550, 0, 250, 2);
        var path = new RocketPath(start, start with { X = 850 }, 1, false);
        var (sin, cos) = double.SinCosPi(1d / 180);
        var target = Ship(850 + 3 * cos, 550 + 3 * sin);
        Assert.Equal(1, ContactTime.First(path, target)!.Value, 12);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0.125)]
    [InlineData(10)]
    [InlineData(25)]
    public void TranslatingAlongFlightPreservesTangencyAndMiss(double offset)
    {
        var origin = 1e15;
        var start = new RocketSnapshot(default, default, origin, 100, 0, 250, 2);
        var path = new RocketPath(start, start with { X = origin + 25 }, 1, false);
        Assert.Null(ContactTime.First(path, Ship(origin + offset, 103.5)));
        Assert.Null(ContactTime.First(path, Ship(origin + offset, 103.001)));
        Assert.Equal(offset / 25, ContactTime.First(path, Ship(origin + offset, 103))!.Value, 13);
    }

    [Fact]
    public void MovingTargetUsesRelativeDisplacement()
    {
        Assert.Equal(0.4, ContactTime.First(Rocket(), Ship(15, dx: -10))!.Value, 13);
        Assert.Equal(0.5 - 3 / Math.Sqrt(800), ContactTime.First(Rocket(), Ship(10, 10, dy: -20))!.Value, 13);
        Assert.Null(ContactTime.First(Rocket(), Ship(4, dx: 20)));
        Assert.Equal(0, ContactTime.First(Rocket(), Ship(3, dx: 20))!.Value);
    }

    [Fact]
    public void ShipStopsAtActualWallTimeAndRemainsATarget()
    {
        Assert.Equal(0.2, ContactTime.First(Rocket(), Ship(9, dx: -5, stop: 0.5))!.Value, 13);
        Assert.Equal(0.45, ContactTime.First(Rocket(), Ship(8, dx: 4, stop: 0.25))!.Value, 13);
        Assert.Equal(0.45, ContactTime.First(Rocket(), Ship(12, stop: 0))!.Value, 13);
        Assert.Null(ContactTime.First(Rocket(), Ship(21, dx: 4, stop: 0.25)));
    }

    [Fact]
    public void ExitClipsBothObjectsAtTheSameTimeAndAllowsContactAtExit()
    {
        var path = Rocket(8, exit: 0.4);
        Assert.Equal(0.4, ContactTime.First(path, Ship(15, dx: -10))!.Value, 13);
        Assert.Null(ContactTime.First(path, Ship(15.000000001, dx: -10)));
        Assert.Equal(0, ContactTime.First(Rocket(0, exit: 0), Ship(3))!.Value);
        Assert.Null(ContactTime.First(Rocket(0, exit: 0), Ship(4, dx: -10)));
    }

    [Fact]
    public void InvalidPathsAndOverflowAreTechnicalFailures()
    {
        Assert.Throws<ArithmeticException>(() => ContactTime.First(Rocket(exit: -1), Ship(10)));
        Assert.Throws<ArithmeticException>(() => ContactTime.First(Rocket(), Ship(10, stop: 1.1)));
        Assert.Throws<ArithmeticException>(() => ContactTime.First(Rocket(double.NaN), Ship(10)));
        Assert.Throws<ArithmeticException>(() => ContactTime.First(Rocket(double.MaxValue), Ship(10)));
        Assert.Throws<ArithmeticException>(() => ContactTime.First(Rocket(1e150), Ship(10, 1e100)));
    }
}
