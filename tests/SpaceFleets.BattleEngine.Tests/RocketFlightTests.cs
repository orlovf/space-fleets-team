using System;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class RocketFlightTests
{
    private static readonly BattleWorldSettings Field = new(100, 80, 1, Formation.Mirror, 15, 0, 5, 42);

    [Theory]
    [InlineData(90, 40, 0, 100, 40)]
    [InlineData(10, 40, 180, 0, 40)]
    [InlineData(50, 70, 90, 50, 80)]
    [InlineData(50, 10, 270, 50, 0)]
    public void ExitingCenterLeavesOnlyThePathUntilExit(double x, double y, double heading, double endX, double endY)
    {
        var rocket = new RocketSnapshot(default, default, x, y, heading, 250, 2);
        var path = new RocketFlight(rocket).Advance(Field, 0.1);
        Assert.Equal(new RocketPath(rocket, rocket with { X = endX, Y = endY }, 0.4, true), path);
    }

    [Theory]
    [InlineData(95, 70, 45, 100, 75)]
    [InlineData(90, 75, 45, 95, 80)]
    [InlineData(5, 5, 225, 0, 0)]
    public void DiagonalExitClipsBothAxesAtTheFirstContact(double x, double y, double heading, double endX, double endY)
    {
        var rocket = new RocketSnapshot(default, default, x, y, heading, 250, 2);
        var path = new RocketFlight(rocket).Advance(Field, 0.1);
        Assert.True(path.Exited);
        Assert.Equal(5 * Math.Sqrt(2) / 25, path.EndFraction, 12);
        Assert.Equal(endX, path.End.X, 12);
        Assert.Equal(endY, path.End.Y, 12);
    }

    [Theory]
    [InlineData(25, 180)]
    [InlineData(12.5, 120)]
    [InlineData(12.5, 240)]
    public void ExactContactAtTickEndExitsAtTimeZeroOfNextTick(double x, double heading)
    {
        var rocket = new RocketSnapshot(default, default, x, 40, heading, 250, 2);
        var contact = new RocketFlight(rocket).Advance(Field, 0.1);
        Assert.False(contact.Exited);
        Assert.Equal(1, contact.EndFraction);
        Assert.Equal(0, contact.End.X);
        var exit = new RocketFlight(contact.End).Advance(Field, 0.1);
        Assert.Equal(new RocketPath(contact.End, contact.End, 0, true), exit);
    }

    [Fact]
    public void RoundedEndpointAtTheRightWallRemainsInPlay()
    {
        var field = Field with { Width = 1000, Height = 600 };
        var rocket = new RocketSnapshot(default, default, 981.7161574595208, 100, 43, 250, 2);
        var contact = new RocketFlight(rocket).Advance(field, 0.1);
        Assert.Equal(1000, contact.End.X);
        Assert.False(contact.Exited);
        Assert.Equal(1, contact.EndFraction);
        Assert.True(new RocketFlight(contact.End).Advance(field, 0.1).Exited);
    }

    [Fact]
    public void RadiusDoesNotShortenFlightOrPreventTravelAlongAnEdge()
    {
        var rocket = new RocketSnapshot(default, default, 74, 0, 0, 250, 2);
        var path = new RocketFlight(rocket).Advance(Field, 0.1);
        Assert.Equal(new RocketPath(rocket, rocket with { X = 99 }, 1, false), path);
    }
}
