using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class MeteorCollisionTests
{
    private readonly BattleReady ready = BattleStateTests.CreateReady();

    private ShipPath Target(int number, double y = 30, double x = 20, int side = 1, bool active = true)
    {
        var ship = ready.Ships[side];
        var target = ship with
        {
            Id = new ShipId(ship.Id.FleetId, number),
            X = x,
            Y = y,
            Radius = 1,
            Speed = 0,
            IsActive = active
        };
        return new ShipPath(target, target, 1);
    }

    private RocketPath Rocket(double y)
    {
        var ship = ready.Ships[0];
        var id = new RocketId(ready.Battle.BattleId, ship.PlayerId, Guid.NewGuid());
        var start = new RocketSnapshot(id, ship.Id, 20, y, 270, 250, 2);
        return new RocketPath(start, start with { Y = y - 25 }, 1, false);
    }

    private MeteorPath Meteor(double y, int wave = 1, int index = 0)
    {
        var id = new MeteorId(ready.Battle.BattleId, wave, index);
        var start = new MeteorSnapshot(id, 20, y, 270, 100, 2);
        return new MeteorPath(start, start with { Y = y - 10 }, 1, false);
    }

    [Theory]
    [InlineData(38, 37, DestructionCause.RocketImpact, DestructionCause.MeteorImpact, 0.9)]
    [InlineData(43, 35, DestructionCause.MeteorImpact, DestructionCause.RocketImpact, 0.6)]
    public void EarlierLossLetsTheOtherSourceReachTheNextTarget(double rocketY, double meteorY,
        DestructionCause first, DestructionCause second, double lastTime)
    {
        var near = Target(1);
        var far = Target(2, 25);
        var losses = CollisionResolver.Resolve([far, near], [Rocket(rocketY)], [Meteor(meteorY)]);
        Assert.Equal(0.2, losses.Ships[near.Start.Id], 12);
        Assert.Equal(lastTime, losses.Ships[far.Start.Id], 12);
        Assert.Equal(new[] { first, first, second, second }, losses.Events.Select(e => e.Cause!.Value));
        Assert.Equal(new[] { near.Start.Id, far.Start.Id },
            losses.Events.Where(e => e.ShipId.HasValue).Select(e => e.ShipId!.Value));
    }

    [Theory]
    [InlineData(0, DestructionCause.RocketImpact)]
    [InlineData(-0.75e-9, DestructionCause.MeteorImpact)]
    [InlineData(0.75e-9, DestructionCause.RocketImpact)]
    public void SharedTargetHasOnlyTheFirstCauseAndBothSourcesAreLost(double offset, DestructionCause cause)
    {
        var target = Target(1);
        var rocket = Rocket(38);
        var meteor = Meteor(35 + 10 * offset);
        var losses = CollisionResolver.Resolve([target], [rocket], [meteor]);
        var time = 0.2 + Math.Min(offset, 0);
        Assert.Equal(time, Assert.Single(losses.Rockets).Value, 12);
        Assert.Equal(time, Assert.Single(losses.Meteors).Value, 12);
        Assert.Equal(time, Assert.Single(losses.Ships).Value, 12);
        Assert.Equal(3, losses.Events.Count);
        Assert.All(losses.Events, e =>
        {
            Assert.Equal(BattleEventKind.ObjectsDestroyed, e.Kind);
            Assert.Equal(time, e.ContactFraction!.Value, 12);
        });
        Assert.Equal(cause, losses.Events[0].Cause);
        Assert.Equal(cause, Assert.Single(losses.Events, e => e.ShipId == target.Start.Id).Cause);
        Assert.Equal(DestructionCause.RocketImpact, Assert.Single(losses.Events, e => e.RocketId == rocket.Start.Id).Cause);
        Assert.Equal(DestructionCause.MeteorImpact, Assert.Single(losses.Events, e => e.MeteorId == meteor.Start.Id).Cause);
    }

    [Fact]
    public void ContactsDoNotExtendTheWindowAndTiesUseSourceThenShipOrder()
    {
        var ships = new[] { Target(2), Target(1) };
        var rockets = new[] { Rocket(38), Rocket(38) };
        var meteors = new[] { Meteor(35, 2), Meteor(35, 1, 1), Meteor(35), Meteor(35 + 7.5e-9, 3), Meteor(35 + 15e-9, 4) };
        var losses = CollisionResolver.Resolve(ships, rockets, meteors);
        Assert.Equal(losses.Events, CollisionResolver.Resolve(ships.Reverse().ToArray(),
            rockets.Reverse(), meteors.Reverse()).Events);
        Assert.Equal(8, losses.Events.Count);
        Assert.Equal(rockets.MinBy(r => r.Start.Id.OrderId)!.Start.Id, losses.Events[0].RocketId);
        Assert.Equal(ships[1].Start.Id, losses.Events[1].ShipId);
        Assert.Equal(ships[0].Start.Id, losses.Events[2].ShipId);
        Assert.Equal(rockets.MaxBy(r => r.Start.Id.OrderId)!.Start.Id, losses.Events[3].RocketId);
        Assert.Equal(new[] { meteors[2], meteors[1], meteors[0], meteors[3] }.Select(m => m.Start.Id),
            losses.Events.Skip(4).Select(e => e.MeteorId!.Value));
        Assert.DoesNotContain(meteors[4].Start.Id, losses.Meteors.Keys);
    }

    [Fact]
    public void OneMeteorHitsBothSidesAtTangencyButCannotHitALaterShip()
    {
        var left = Target(1, x: 17, side: 0);
        var right = Target(1, x: 23);
        var later = Target(2, y: 26);
        var losses = CollisionResolver.Resolve([later, left, right], [], [Meteor(35)]);
        Assert.Equal(0.5, Assert.Single(losses.Meteors).Value, 12);
        Assert.Equal(0.5, losses.Ships[left.Start.Id], 12);
        Assert.Equal(0.5, losses.Ships[right.Start.Id], 12);
        Assert.DoesNotContain(later.Start.Id, losses.Ships.Keys);
        Assert.Equal(3, losses.Events.Count);
        Assert.All(losses.Events, e => Assert.Equal(DestructionCause.MeteorImpact, e.Cause));
    }

    [Fact]
    public void ContactAtClippedExitTakesPrecedenceOverLeavingTheField()
    {
        var target = Target(1, x: 67, y: 9).Start with { Radius = 5 };
        // At t=0.5 the centres differ by (12, 9), exactly the sum of radii.
        var ship = new ShipPath(target, target with { X = 57 }, 1);
        var tick = new TickDraft([target], [default]);
        tick.Spawn(Meteor(5).Start with { X = 50, Radius = 10 });
        var paths = tick.MoveMeteors();
        Assert.True(paths[0].Exited);
        var losses = CollisionResolver.Resolve([ship], [], paths);
        tick.ApplyMeteorLosses(paths, losses.Meteors);
        Assert.Equal(0.5, Assert.Single(losses.Ships).Value);
        Assert.Equal(0.5, paths[0].EndFraction);
        Assert.Equal(0, paths[0].End.Y);
        Assert.False(paths[0].Exited);
        Assert.Empty(tick.Meteors);
    }

    [Fact]
    public void OverlappingFlightsIgnoreEachOtherAndInactiveShips()
    {
        var losses = CollisionResolver.Resolve([Target(1, active: false), Target(2, y: 20, side: 0)],
            [Rocket(38), Rocket(38)], [Meteor(35), Meteor(35, 2)]);
        Assert.Empty(losses.Events);
        Assert.Empty(losses.Meteors);
        Assert.Empty(losses.Rockets);
        Assert.Empty(losses.Ships);
    }
}
