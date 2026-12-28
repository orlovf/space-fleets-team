using System;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class FlightPathTests
{
    private static ShipPath Ship(double x, double y = 0, double dx = 0, double stop = 1)
    {
        var start = new ShipSnapshot(default, default, x, y, 0, 0, 1, true, null);
        return new ShipPath(start, start with { X = x + dx }, stop);
    }

    [Fact]
    public void RocketAdapterCopiesClippedCoordinatesAndInitialRadiusExactly()
    {
        var start = new RocketSnapshot(default, default, Math.BitIncrement(7), 11, 45, 250, 2);
        var end = start with { X = 17, Y = Math.BitDecrement(21), Radius = 9 };
        var path = new RocketPath(start, end, 0.375, true);
        Assert.Equal(new FlightPath(start.X, 11, 17, end.Y, 2, 0.375), FlightPath.FromRocket(path));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1)]
    public void TangencyAndNearestMissOnEitherSide(int side)
    {
        var path = new FlightPath(0, 0, 16, 0, 3, 1);
        Assert.Equal(0.25, ContactTime.First(path, Ship(4, side * 4)));
        Assert.Null(ContactTime.First(path, Ship(4, side * Math.BitIncrement(4))));
    }

    [Fact]
    public void StoppedShipRemainsATargetUntilAndIncludingExit()
    {
        var path = new FlightPath(0, 0, 12, 0, 3, 0.75);
        // After the ship stops at t = 0.25 the body continues at 16 units per tick.
        Assert.Equal(0.5, ContactTime.First(path, Ship(10, dx: 2, stop: 0.25)));
        Assert.Equal(0.75, ContactTime.First(path, Ship(14, dx: 2, stop: 0.25)));
        Assert.Null(ContactTime.First(path, Ship(15, dx: 2, stop: 0.25)));
    }
}
