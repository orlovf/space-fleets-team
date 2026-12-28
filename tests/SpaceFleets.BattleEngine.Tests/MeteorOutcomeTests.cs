using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class MeteorOutcomeTests
{
    private static BattleReady World()
    {
        var ready = BattleStateTests.CreateReady();
        return ready with
        {
            Battle = ready.Battle with { SelectedProfile = BattleRules.MeteorsProfile },
            Settings = ready.Settings with { Width = 1000, Height = 600, Seed = 0, InitialSpeed = 0 },
            Ships = [.. ready.Ships.Select(s => s with { Speed = 0 })]
        };
    }

    private static void StartMoving(BattleState state, ShipSnapshot ship, int tick)
    {
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId,
            ship.Id, Guid.NewGuid(), tick, new StartMove());
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(order).Status);
    }

    [Fact]
    public void ContactClipsBothPathsAndOnlyTheSurvivingMeteorFliesOn()
    {
        var ready = World();
        var target = ready.Ships[0] with { X = 50, Y = 567.5, HeadingDegrees = 90 };
        var opponent = ready.Ships[1];
        var state = BattleState.ForReplay(ready with
        {
            Settings = ready.Settings with { ShipsPerFleet = 2 },
            Ships = [target, target with { Id = new ShipId(target.Id.FleetId, 2), X = 200 },
                opponent, opponent with { Id = new ShipId(opponent.Id.FleetId, 2), X = 800 }]
        });
        for (var tick = 1; tick < 100; tick++)
            state.Advance(tick);
        state.Orders.OpenTick(100);
        StartMoving(state, target, 100);
        var hit = state.Advance(100);
        var path = hit.MeteorPaths[0];
        Assert.Equal(new MeteorPath(path.Start, path.Start with { Y = 595 }, 0.5, false), path);
        Assert.Equal(target with { Y = 570, IsActive = false }, hit.Ships[0]);
        var survivor = Assert.Single(hit.Meteors);
        Assert.Equal(hit.MeteorPaths[1].End, survivor);
        Assert.Equal(BattleEventKind.BattleContinues, hit.Events[^1].Kind);
        Assert.Same(hit, state.Advance(100));

        var next = state.Advance(101);
        Assert.Equal(survivor, Assert.Single(next.MeteorPaths).Start);
        Assert.Equal(survivor with { Y = 580 }, Assert.Single(next.Meteors));
        Assert.Equal(hit.Ships[0], next.Ships[0]);
        Assert.DoesNotContain(next.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
    }

    [Theory]
    [InlineData(0, BattleResultReason.TickLimit)]
    [InlineData(1, BattleResultReason.Elimination)]
    [InlineData(2, BattleResultReason.MutualDestruction)]
    public void LastWaveResolvesBirthAndEndContactsBeforePublishingOnce(int casualties, BattleResultReason reason)
    {
        // Wait between all lanes until wave 11 has passed, then enter the lanes of wave 12.
        var ready = World();
        var first = ready.Ships[0] with { X = 480, Y = 580, HeadingDegrees = 180 };
        var second = ready.Ships[1] with { X = 520, Y = 565, HeadingDegrees = 0 };
        var results = new List<BattleResult>();
        var state = BattleState.ForReplay(ready with { Ships = [first, second] }, onCompleted: results.Add);
        for (var tick = 1; tick < 1195; tick++)
            state.Advance(tick);
        state.Orders.OpenTick(1195);
        foreach (var ship in state.Ready.Ships.Take(casualties))
            StartMoving(state, ship, 1195);
        for (var tick = 1195; tick < 1200; tick++)
            state.Advance(tick);
        Assert.Empty(results);
        var last = state.Advance(1200);
        Assert.Equal(2 - casualties, last.Meteors.Length);
        Assert.Equal(2, last.MeteorPaths.Length);
        Assert.Equal(BattleEventKind.MeteorCreated, last.Events[0].Kind);
        Assert.Equal(BattleEventKind.MeteorCreated, last.Events[1].Kind);
        Assert.Equal(BattleEventKind.ObjectsMoved, last.Events[2].Kind);
        Assert.Equal(5 + 2 * casualties, last.Events.Length);
        for (var index = 0; index < casualties; index++)
        {
            // The first ship already overlaps at birth, the second touches at t = 1.
            var path = last.MeteorPaths[index];
            var impact = new BattleEvent(BattleEventKind.ObjectsDestroyed)
            {
                Cause = DestructionCause.MeteorImpact,
                ContactFraction = index
            };
            Assert.Equal(new MeteorId(last.BattleId, 12, index), path.Start.Id);
            Assert.Equal(new MeteorPath(path.Start, path.Start with { Y = 600 - 10 * index }, index, false), path);
            Assert.Equal(impact with { MeteorId = path.Start.Id }, last.Events[3 + 2 * index]);
            Assert.Equal(impact with { ShipId = last.Ships[index].Id }, last.Events[4 + 2 * index]);
            Assert.False(last.Ships[index].IsActive);
            Assert.Equal(0, last.Ships[index].Speed);
        }

        FleetId? winner = casualties == 1 ? second.Id.FleetId : null;
        Assert.Equal(reason, last.Result!.Reason);
        Assert.Equal(winner, last.Result.WinnerFleetId);
        Assert.Equal(new BattleEvent(winner.HasValue ? BattleEventKind.WinnerDetermined : BattleEventKind.Draw)
        {
            WinnerFleetId = winner,
            ResultReason = reason
        }, last.Events[^2]);
        Assert.Equal(BattleEventKind.BattleEnded, last.Events[^1].Kind);
        Assert.Same(last, state.Advance(1200));
        Assert.Throws<InvalidOperationException>(() => state.Advance(1201));
        Assert.Same(last.Result, Assert.Single(results));
    }
}
