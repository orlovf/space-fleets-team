using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class CollisionResolverTests
{
    private readonly BattleReady ready = BattleStateTests.CreateReady();

    private ShipPath Target(int number, double x, double y = 0, bool friendly = false, bool active = true)
    {
        var ship = ready.Ships[friendly ? 0 : 1];
        var start = ship with
        {
            Id = new ShipId(ship.Id.FleetId, number),
            X = x,
            Y = y,
            Radius = 1,
            Speed = 0,
            IsActive = active
        };
        return new ShipPath(start, start, 1);
    }

    private RocketPath Rocket(double x = 0, double y = 0)
    {
        var ship = ready.Ships[0];
        var id = new RocketId(ready.Battle.BattleId, ship.PlayerId, Guid.NewGuid());
        var start = new RocketSnapshot(id, ship.Id, x, y, 0, 250, 2);
        return new RocketPath(start, start with { X = x + 25 }, 1, false);
    }

    [Fact]
    public void OnlyTheFirstLiveEnemyIsHitEvenWhenTheRocketWouldPassThroughBoth()
    {
        var first = Target(3, 10);
        var losses = CollisionResolver.Resolve(
            [Target(4, 20), Target(1, 0, friendly: true), Target(2, 4, friendly: true),
             Target(1, 5, active: false), Target(2, 7, 3.01), first], [Rocket()]);
        Assert.Equal(first.Start.Id, Assert.Single(losses.Ships).Key);
        Assert.Equal(0.28, Assert.Single(losses.Rockets).Value, 12);
        Assert.Equal(2, losses.Events.Count);
    }

    [Fact]
    public void EarlierDestructionLetsTheTrailingRocketReachTheNextTarget()
    {
        var ships = new[] { Target(1, 12), Target(2, 22) };
        var rockets = new[] { Rocket(), Rocket(5) };
        var losses = CollisionResolver.Resolve(ships, rockets);
        Assert.Equal(0.16, losses.Rockets[rockets[1].Start.Id], 12);
        Assert.Equal(0.76, losses.Rockets[rockets[0].Start.Id], 12);
        Assert.Equal(2, losses.Ships.Count);
        Assert.Equal(4, losses.Events.Count);
        var reversed = CollisionResolver.Resolve(ships.Reverse().ToArray(), rockets.Reverse());
        Assert.Equal(losses.Events, reversed.Events);
    }

    [Fact]
    public void SimultaneousPairsConsumeEveryParticipantOnceInStableOrder()
    {
        var ships = new[] { Target(2, 10, 3), Target(1, 10, -3) };
        var rockets = new[] { Rocket(), Rocket() };
        var losses = CollisionResolver.Resolve(ships, rockets);
        Assert.Equal(2, losses.Ships.Count);
        Assert.Equal(2, losses.Rockets.Count);
        Assert.Equal(4, losses.Events.Count);
        Assert.All(losses.Events, e => Assert.Equal(0.4, e.ContactFraction!.Value, 12));
        Assert.Equal(losses.Events, CollisionResolver.Resolve(ships.Reverse().ToArray(), rockets).Events);
        Assert.Equal(losses.Events, CollisionResolver.Resolve(ships, rockets.Reverse()).Events);
    }

    [Fact]
    public void DestroyedRocketCannotAnchorAnotherRocketsGroup()
    {
        var ignored = Target(2, 18);
        var first = Target(3, 10 + 25 * 0.75e-9, 13);
        var second = Target(4, 10 + 25 * 1.5e-9, 7);
        var losses = CollisionResolver.Resolve([Target(1, 10), ignored, first, second], [Rocket(5), Rocket(y: 10)]);
        Assert.DoesNotContain(ignored.Start.Id, losses.Ships.Keys);
        Assert.Equal(3, losses.Ships.Count);
        Assert.Equal(0.4 + 0.75e-9, losses.Ships[first.Start.Id], 12);
        Assert.Equal(losses.Ships[first.Start.Id], losses.Ships[second.Start.Id]);
    }

    [Theory]
    [InlineData(-27, 2)]
    [InlineData(-25, 1)]
    [InlineData(-23, 1)]
    [InlineData(-21, 1)]
    public void TangenciesNearStartUseActualTimesBeforeGrouping(int exponent, int count)
    {
        var gap = Math.ScaleB(1d, exponent);
        var rocket = Rocket(100, 100);
        var first = Target(1, 100, 103);
        var next = Target(2, 100 + gap, 97);
        var losses = CollisionResolver.Resolve([first, next], [rocket]);
        var reversed = CollisionResolver.Resolve([next, first], [rocket]);
        Assert.Equal(losses.Events, reversed.Events);
        Assert.Equal(count, losses.Ships.Count);
        Assert.Equal(0, losses.Ships[first.Start.Id]);
        Assert.Equal(0, Assert.Single(losses.Rockets).Value);
        Assert.Equal(count + 1, losses.Events.Count);
        Assert.Equal(gap / 25, ContactTime.First(FlightPath.FromRocket(rocket), next)!.Value, 15);
    }

    [Theory]
    [InlineData(0.999, 2)]
    [InlineData(1, 2)]
    [InlineData(1.001, 1)]
    public void TangentContactsIncludeTheExactWindowBoundary(double factor, int expected)
    {
        // At factor 1 the exact time difference is 2^-26 / (10^9 * 2^-26).
        var gap = Math.ScaleB(1d, -26);
        var dx = 25 - 1e9 * gap;
        ShipPath MovingTarget(int number, double x, double y)
        {
            var start = Target(number, x, y).Start with { HeadingDegrees = 0, Speed = dx * 10 };
            return new ShipPath(start, start with { X = x + dx }, 1);
        }

        var a = MovingTarget(1, 107.5, 103);
        var b = MovingTarget(2, 107.5 + gap * factor, 97);
        var rocket = Rocket(100, 100);
        var losses = CollisionResolver.Resolve([a, b], [rocket]);
        Assert.Equal(expected, losses.Ships.Count);
        Assert.Contains(a.Start.Id, losses.Ships.Keys);
        Assert.Single(losses.Rockets);
        Assert.Equal(expected + 1, losses.Events.Count);
        Assert.All(losses.Events, e => Assert.Equal(0.50331648, e.ContactFraction!.Value, 13));
        Assert.Equal(losses.Events, CollisionResolver.Resolve([b, a], [rocket]).Events);
    }

    [Fact]
    public void GroupToleranceIsMeasuredFromTheFirstContactWithoutChaining()
    {
        var a = Target(1, 10);
        var b = Target(2, 10 + 25 * 0.75e-9);
        var c = Target(3, 10 + 25 * 1.5e-9);
        var losses = CollisionResolver.Resolve([c, b, a], [Rocket()]);
        Assert.Equal(2, losses.Ships.Count);
        Assert.Equal(losses.Ships[a.Start.Id], losses.Ships[b.Start.Id]);
        Assert.DoesNotContain(c.Start.Id, losses.Ships.Keys);
    }

    private BattleState Fire(double x, ShipSnapshot target)
    {
        var shooter = ready.Ships[0] with { X = x, Speed = 0 };
        var state = new BattleState(ready with { Ships = [shooter, target] });
        state.Orders.OpenTick(1);
        var order = new ShipOrder(ready.Battle.BattleId, shooter.PlayerId, shooter.Id.FleetId, shooter.Id,
            Guid.NewGuid(), 1, new Fire());
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(shooter.PlayerId).Submit(order).Status);
        return state;
    }

    [Fact]
    public void ShipStoppedEarlyIsHitWhileAtRest()
    {
        var state = Fire(590, ready.Ships[1] with { X = 615, Speed = 1000, HeadingDegrees = 0 });
        var hit = state.Advance(1);
        Assert.False(hit.Ships[1].IsActive);
        Assert.Equal(625, hit.Ships[1].X);
        Assert.Equal(0.72, Assert.Single(hit.RocketPaths).EndFraction, 12);
        Assert.Empty(hit.Rockets);
    }

    [Fact]
    public void ImpactAtExitTakesPrecedenceAndFreezesTheMovingTarget()
    {
        var state = Fire(620, ready.Ships[1] with { X = 625, Y = 288, Speed = 500, HeadingDegrees = 270 });
        var hit = state.Advance(1);
        Assert.False(hit.Ships[1].IsActive);
        Assert.Equal(248, hit.Ships[1].Y, 10);
        Assert.Equal(0, hit.Ships[1].Speed);
        var path = Assert.Single(hit.RocketPaths);
        Assert.False(path.Exited);
        Assert.Equal(0.8, path.EndFraction, 12);
        Assert.Equal(640, path.End.X, 10);
        Assert.Empty(hit.Rockets);
        Assert.Equal(BattleEventKind.WinnerDetermined, hit.Events[^2].Kind);
        Assert.Equal(BattleEventKind.BattleEnded, hit.Events[^1].Kind);
        Assert.Throws<InvalidOperationException>(() => state.Advance(2));
        Assert.Same(hit, state.Advance(1));
    }

    [Fact]
    public void ArithmeticFailureDiscardsTheEntireTick()
    {
        var state = Fire(80, ready.Ships[1] with { Radius = double.MaxValue });
        Assert.Throws<ArithmeticException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
        Assert.Empty(state.CurrentSnapshot.Rockets);
        Assert.Throws<InvalidOperationException>(() => state.Advance(1));
    }
}
