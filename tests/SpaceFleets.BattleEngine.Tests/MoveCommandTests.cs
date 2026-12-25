using System;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class MoveCommandTests
{
    private sealed class Body(double x, double y, double heading, double speed, double radius = 10) : IMovable
    {
        public double X { get; set; } = x;
        public double Y { get; set; } = y;
        public double Speed { get; set; } = speed;
        public double HeadingDegrees { get; } = heading;
        public double Radius { get; } = radius;
    }

    [Theory]
    [InlineData(0, 101, 51)]
    [InlineData(90, 51, 101)]
    [InlineData(180, 1, 51)]
    [InlineData(270, 51, 1)]
    public void AxialMotionHasNoPerpendicularDrift(double heading, double x, double y)
    {
        var body = new Body(51, 51, heading, 500, 1);
        Assert.True(new MoveCommand(body, 200, 200, 0.1).Execute());
        Assert.Equal((x, y), (body.X, body.Y));
        Assert.Equal(heading, body.HeadingDegrees);
    }

    [Theory]
    [InlineData(85, 40, 0, 90, 40, 0)]
    [InlineData(14, 40, 180, 10, 40, 0)]
    [InlineData(33, 69, 90, 33, 70, 0)]
    [InlineData(33, 15, 270, 33, 10, 0)]
    [InlineData(90, 40, 0, 90, 40, 0)]
    [InlineData(90, 40, 180, 85, 40, 50)]
    [InlineData(90, 40, 90, 90, 45, 50)]
    [InlineData(10, 70, 270, 10, 65, 50)]
    [InlineData(90, 70, 45, 90, 70, 0)]
    public void StopsAtContactButCanTravelInwardOrAlongTheWall(
        double x, double y, double heading, double endX, double endY, double speed)
    {
        var body = new Body(x, y, heading, 50);
        Assert.True(new MoveCommand(body, 100, 80, 0.1).Execute());
        Assert.Equal((endX, endY, speed), (body.X, body.Y, body.Speed));
        Assert.Equal(heading, body.HeadingDegrees);
    }

    [Theory]
    [InlineData(89, 67, 45, 90, 68)]
    [InlineData(87, 69, 45, 88, 70)]
    [InlineData(13, 13, 225, 10, 10)]
    [InlineData(11, 40, 135, 10, 41)]
    [InlineData(45, 11, 315, 46, 10)]
    public void DiagonalUsesFirstContactTimeForBothCoordinates(
        double x, double y, double heading, double endX, double endY)
    {
        var body = new Body(x, y, heading, 5000);
        var move = new MoveCommand(body, 100, 80, 0.1);
        Assert.True(move.Execute());
        Assert.Equal(endX, body.X, 12);
        Assert.Equal(endY, body.Y, 12);
        Assert.Equal(0, body.Speed);
        var stopped = (body.X, body.Y);
        Assert.True(move.Execute());
        Assert.Equal(stopped, (body.X, body.Y));
    }

    [Theory]
    [InlineData(3.500000001, 50, 120)]
    [InlineData(96.499999999, 50, 60)]
    [InlineData(50, 3.500000001, 330)]
    [InlineData(50, 96.499999999, 30)]
    public void NearMissDoesNotStopBeforeTheWall(double x, double y, double heading)
    {
        var body = new Body(x, y, heading, 50, 1);
        Assert.True(new MoveCommand(body, 100, 100, 0.1).Execute());
        Assert.Equal(50, body.Speed);
        Assert.True(body.X > 1 && body.X < 99 && body.Y > 1 && body.Y < 99);
    }

    [Fact]
    public void FractionalPositionUsesModelTimeAndCurrentSpeed()
    {
        var body = new Body(32.75, 12.5, 30, 12.5);
        Assert.True(new MoveCommand(body, 100, 80, 0.1).Execute());
        Assert.Equal(32.75 + 1.25 * Math.Sqrt(3) / 2, body.X, 12);
        Assert.Equal(13.125, body.Y, 12);
        Assert.Equal(12.5, body.Speed);
    }

    [Fact]
    public void InvalidGeometryOrMotionLeavesTheTargetUnchanged()
    {
        Reject(radius: 0);
        Reject(radius: double.NaN);
        Reject(width: double.PositiveInfinity);
        Reject(height: double.NaN);
        Reject(x: 9);
        Reject(x: 91);
        Reject(y: double.NaN);
        Reject(y: 71);
        Reject(heading: -1);
        Reject(heading: 360);
        Reject(heading: double.NaN);
        Reject(seconds: 0);
        Reject(seconds: double.NaN);
        Reject(speed: -1);
        Reject(speed: double.NaN);
        Reject(speed: double.MaxValue, seconds: 2);

        static void Reject(double x = 25, double y = 30, double speed = 5, double heading = 90,
            double radius = 10, double width = 100, double height = 80, double seconds = 0.1)
        {
            var body = new Body(x, y, heading, speed, radius);
            Assert.False(new MoveCommand(body, width, height, seconds).Execute());
            Assert.Equal((x, y, speed), (body.X, body.Y, body.Speed));
        }
    }
}
