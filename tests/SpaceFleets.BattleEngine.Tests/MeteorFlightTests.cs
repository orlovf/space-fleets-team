using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class MeteorFlightTests
{
    private static BattleReady World(int seed = 0, double height = 600)
    {
        var ready = BattleStateTests.CreateReady();
        return ready with
        {
            Settings = ready.Settings with { Width = 1000, Height = height, Seed = seed, InitialSpeed = 0 },
            Ships = [.. ready.Ships.Select(s => s with { Speed = 0 })]
        };
    }

    private static BattleState Start(BattleReady ready, MeteorSchedule? schedule = null) =>
        BattleState.FromRules(ready, BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(),
            [], [], meteors: schedule ?? new MeteorSchedule()));

    private static BattleSnapshot Until(BattleState state, int tick)
    {
        while (state.CurrentSnapshot.Tick < tick)
            state.Advance(state.CurrentSnapshot.Tick + 1);
        return state.CurrentSnapshot;
    }

    [Fact]
    public void WavesMoveOnBirthExitAfterBoundaryAndStillSpawnOnFinalTick()
    {
        var state = Start(World());
        var id = state.Ready.Battle.BattleId;
        Assert.Empty(state.InitialSnapshot.Meteors);
        Assert.Empty(state.InitialSnapshot.MeteorPaths);
        for (var tick = 1; tick < 100; tick++)
        {
            var before = state.Advance(tick);
            Assert.Empty(before.MeteorPaths);
            Assert.Empty(before.Meteors);
            Assert.DoesNotContain(before.Events, e => e.Kind == BattleEventKind.MeteorCreated);
        }
        var first = state.Advance(100);
        Assert.Same(first, state.Advance(100));
        Assert.Equal(2, first.Meteors.Length);
        Assert.Equal(2, first.MeteorPaths.Length);
        for (var index = 0; index < 2; index++)
        {
            var start = new MeteorSnapshot(new MeteorId(id, 1, index), index == 0 ? 50 : 950, 600, 270, 100, 10);
            Assert.Equal(start with { Y = 590 }, first.Meteors[index]);
            Assert.Equal(new MeteorPath(start, first.Meteors[index], 1, false), first.MeteorPaths[index]);
            Assert.Equal(new BattleEvent(BattleEventKind.MeteorCreated) { MeteorId = start.Id }, first.Events[index]);
        }
        Assert.Equal(BattleEventKind.ObjectsMoved, first.Events[2].Kind);
        var next = state.Advance(101);
        Assert.Equal(first.Meteors[0], next.MeteorPaths[0].Start);
        Assert.Equal(580, next.Meteors[0].Y);
        var boundary = Until(state, 159);
        Assert.Equal(2, boundary.Meteors.Length);
        Assert.All(boundary.MeteorPaths, path =>
        {
            Assert.Equal(0, path.End.Y);
            Assert.False(path.Exited);
            Assert.Equal(1, path.EndFraction);
        });
        var exit = state.Advance(160);
        Assert.Same(exit, state.Advance(160));
        Assert.Empty(exit.Meteors);
        Assert.Equal(2, exit.MeteorPaths.Length);
        Assert.All(exit.MeteorPaths, p => Assert.Equal(new MeteorPath(p.Start, p.Start, 0, true), p));
        Assert.DoesNotContain(exit.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
        Assert.Empty(state.Advance(161).MeteorPaths);

        var second = Until(state, 200);
        Assert.Equal(new[] { 250d, 750d }, second.Meteors.Select(m => m.X));
        Assert.All(second.Meteors, m => Assert.Equal(2, m.Id.Wave));
        var last = Until(state, 1200);
        Assert.Equal(BattleResultReason.TickLimit, last.Result!.Reason);
        Assert.Equal(new[] { 450d, 550d }, last.Meteors.Select(m => m.X));
        Assert.All(last.Meteors, m => Assert.Equal(12, m.Id.Wave));
        Assert.Same(last, state.Advance(1200));
        Assert.Equal(590, first.Meteors[0].Y);
        Assert.Equal(2, exit.MeteorPaths.Length);
    }

    [Theory]
    [InlineData(-1, 450, 200)]
    [InlineData(int.MinValue, 400, 150)]
    [InlineData(int.MaxValue, 100, 300)]
    public void InterleavedBattlesAndReplayKeepIndependentSchedules(int seed, double first, double second)
    {
        var ready = World(seed, 1200);
        var schedule = new MeteorSchedule();
        var left = Start(ready, schedule);
        var right = Start(World(), schedule);
        var replay = Start(ready);
        for (var tick = 1; tick <= 200; tick++)
        {
            var snapshot = left.Advance(tick);
            right.Advance(tick);
            Assert.Equal(snapshot, replay.Advance(tick));
        }
        Assert.Equal(new[] { first, 1000 - first, second, 1000 - second }, left.CurrentSnapshot.Meteors.Select(m => m.X));
        Assert.Equal(new[] { 190d, 190d, 1190d, 1190d }, left.CurrentSnapshot.Meteors.Select(m => m.Y));
        Assert.Equal(new[] { 250d, 750d }, right.CurrentSnapshot.Meteors.Select(m => m.X));
        Assert.All(left.CurrentSnapshot.Meteors, m => Assert.Equal(ready.Battle.BattleId, m.Id.BattleId));
        Assert.NotEqual(ready.Battle.BattleId, right.Ready.Battle.BattleId);
    }

    [Theory]
    [InlineData(-8)]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(8)]
    public void VerticalExitPreservesRepresentableOffsetsAtTheBoundary(int ulps)
    {
        // At 600 the adjacent doubles are 2^-43 apart. Eight steps reproduce P2.
        var height = ulps switch
        {
            -1 => Math.BitDecrement(600d),
            1 => Math.BitIncrement(600d),
            _ => 600d + Math.ScaleB(ulps, -43)
        };
        var state = Start(World(height: height));
        var before = Until(state, 158);
        var at = state.Advance(159);
        var after = state.Advance(160);
        Assert.Equal(2, at.MeteorPaths.Length);
        Assert.Equal(height < 600 ? 0 : 2, at.Meteors.Length);
        Assert.Equal(height < 600 ? 0 : 2, after.MeteorPaths.Length);
        Assert.Empty(after.Meteors);
        for (var index = 0; index < 2; index++)
        {
            var start = before.Meteors[index];
            Assert.Equal(height - 590, start.Y);
            var end = start with { Y = Math.Max(0, height - 600) };
            var fraction = Math.Min(1, (height - 590) / 10);
            Assert.Equal(new MeteorPath(start, end, fraction, height < 600), at.MeteorPaths[index]);
            if (height >= 600)
            {
                Assert.Equal(end, at.Meteors[index]);
                Assert.Equal(new MeteorPath(end, end with { Y = 0 }, (height - 600) / 10, true),
                    after.MeteorPaths[index]);
            }
        }
        Assert.Same(after, state.Advance(160));
        Assert.Empty(state.Advance(161).MeteorPaths);
    }

    [Fact]
    public void FractionalExitIsClippedWithoutLosingItsPath()
    {
        var exit = Until(Start(World(height: 605)), 160);
        Assert.Empty(exit.Meteors);
        Assert.Equal(2, exit.MeteorPaths.Length);
        Assert.All(exit.MeteorPaths, path =>
        {
            Assert.Equal(5, path.Start.Y);
            Assert.Equal(0, path.End.Y);
            Assert.Equal(0.5, path.EndFraction);
            Assert.True(path.Exited);
        });
    }

    [Fact]
    public void InvalidConfigurationFailsBeforeFirstTick()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeteorSchedule(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MeteorSchedule(-1));
        var ready = World();
        var narrow = ready with { Settings = ready.Settings with { Width = 199 } };
        narrow.Settings.Validate();
        Assert.Throws<NotSupportedException>(() => Start(narrow));
        Assert.Null(new MeteorSchedule().At(ready.Battle.BattleId, ready.Settings, 0));
    }

    [Fact]
    public void CreationFollowsFireAndPrecedesMovement()
    {
        var state = Start(World());
        var ship = Until(state, 99).Ships[0];
        state.Orders.OpenTick(100);
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId,
            ship.Id, Guid.NewGuid(), 100, new Fire());
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(ship.PlayerId).Submit(order).Status);
        var tick = state.Advance(100);
        Assert.Equal(new[] { BattleEventKind.ShipFired, BattleEventKind.MeteorCreated,
            BattleEventKind.MeteorCreated, BattleEventKind.ObjectsMoved, BattleEventKind.BattleContinues },
            tick.Events.Select(e => e.Kind));
        Assert.Single(tick.RocketPaths);
        Assert.Equal(2, tick.MeteorPaths.Length);
    }

    private sealed class BrokenClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => throw new ApplicationException();
    }

    [Fact]
    public void FailureAfterFlightDoesNotPublishFinalWave()
    {
        var ready = World();
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(),
            [], [], meteors: new MeteorSchedule());
        var state = BattleState.FromRules(ready, rules, new BrokenClock());
        var previous = Until(state, 1199);
        Assert.Throws<ApplicationException>(() => state.Advance(1200));
        Assert.Same(previous, state.CurrentSnapshot);
        Assert.Empty(previous.Meteors);
        Assert.Empty(previous.MeteorPaths);
        Assert.Null(state.Result);
        Assert.Throws<InvalidOperationException>(() => state.Advance(1200));
    }

    [Fact]
    public void PublicReplayKeepsMeteorsDisabled()
    {
        var ready = World();
        var tick = Until(BattleState.ForReplay(ready), 100);
        Assert.Empty(tick.Meteors);
        Assert.Empty(tick.MeteorPaths);
        Assert.DoesNotContain(tick.Events, e => e.Kind == BattleEventKind.MeteorCreated);
        Assert.All(BattleRules.Profiles, profile => Assert.DoesNotContain(profile.Rules, r => r.RuleId == "meteors"));
    }
}
