using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class FireTests
{
    private static ShipOrder Submit(BattleState state, ShipAction action, int index = 0, Guid? id = null)
    {
        var ship = state.Ships[index];
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId, ship.Id,
            id ?? Guid.NewGuid(), state.CurrentSnapshot.Tick + 1, action);
        var sink = state.Orders.Bind(ship.PlayerId);
        var receipt = sink.Submit(order);
        Assert.Equal(OrderStatus.Accepted, receipt.Status);
        Assert.Same(receipt, sink.Submit(order));
        return order;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReplacementReceivesEachOrderIdentityAndCannotReuseThePreviousOne(bool reuse)
    {
        var ready = BattleStateTests.CreateReady();
        var factory = new RocketFactory();
        RocketId? previous = null;
        ICommand Replace(FireContext context)
        {
            var id = reuse ? previous ?? context.Id : context.Id;
            previous = context.Id;
            return new FireCommand(context.Weapon, id, factory);
        }

        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(), [],
            [new("alternate", 0, Replace, ReplacesBase: true)]);
        var state = BattleState.FromRules(ready, rules);
        state.Orders.OpenTick(1);
        var first = Submit(state, new Fire());
        var snapshot = state.Advance(1);
        var firstId = new RocketId(first.BattleId, first.PlayerId, first.OrderId);
        Assert.Equal(firstId, Assert.Single(snapshot.Rockets).Id);
        state.Orders.OpenTick(2);
        var second = Submit(state, new Fire());
        var secondId = new RocketId(second.BattleId, second.PlayerId, second.OrderId);
        Assert.NotEqual(firstId, secondId);
        if (reuse)
        {
            Assert.Throws<InvalidOperationException>(() => state.Advance(2));
            Assert.Same(snapshot, state.CurrentSnapshot);
            Assert.Single(state.CurrentSnapshot.Rockets);
            Assert.Equal(OrderStatus.Closed, state.Orders.Bind(second.PlayerId).Submit(second).Status);
        }
        else
        {
            Assert.Equal(new[] { firstId, secondId }, state.Advance(2).Rockets.Select(r => r.Id));
        }
        Assert.Equal(secondId, previous);
    }

    [Fact]
    public void LaunchUsesNewHeadingAndPreMovementCenterOnlyOnce()
    {
        var state = new BattleState(BattleStateTests.CreateReady());
        state.Orders.OpenTick(1);
        var fire = Submit(state, new Fire());
        Submit(state, new Turn(-90));
        var first = state.Advance(1);
        var id = new RocketId(fire.BattleId, fire.PlayerId, fire.OrderId);
        var start = new RocketSnapshot(id, fire.ShipId, 80, 240, 270, 250, 2);
        var end = start with { Y = 215 };
        Assert.Equal(new RocketPath(start, end, 1, false), Assert.Single(first.RocketPaths));
        Assert.Equal(end, Assert.Single(first.Rockets));
        Assert.Equal(239.25, first.Ships[0].Y);
        Assert.Same(first, state.Advance(1));
        Assert.Empty(state.InitialSnapshot.Rockets);
        Assert.NotEqual(first, first with { Rockets = [] });
        Assert.NotEqual(first, first with { RocketPaths = [] });
        var copy = first with { Rockets = [end], RocketPaths = [new RocketPath(start, end, 1, false)] };
        Assert.Equal(first, copy);
        Assert.Equal(first.GetHashCode(), copy.GetHashCode());

        state.Orders.OpenTick(2);
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(fire.PlayerId).Submit(fire).Status);
        Submit(state, new Turn(90));
        Submit(state, new Fire());
        var next = state.Advance(2);
        Assert.Equal(2, next.Rockets.Length);
        Assert.Equal(end with { Y = 190 }, next.Rockets[0]);
        Assert.Equal(105, next.Rockets[1].X);
        Assert.Equal(239.25, next.Rockets[1].Y);
        Assert.Single(next.Events, e => e.Kind == BattleEventKind.ShipFired);
        Assert.Equal(end, Assert.Single(first.Rockets));
    }

    [Fact]
    public void SameOrderIdFromOpposingPlayersProducesDistinctRocketsInParticipantOrder()
    {
        var state = new BattleState(BattleStateTests.CreateReady());
        state.Orders.OpenTick(1);
        var right = Submit(state, new Fire(), 1);
        var left = Submit(state, new Fire(), id: right.OrderId);
        var snapshot = state.Advance(1);
        Assert.Equal(new[] { left.PlayerId, right.PlayerId }, snapshot.Rockets.Select(r => r.Id.PlayerId));
        Assert.NotEqual(snapshot.Rockets[0].Id, snapshot.Rockets[1].Id);
        Assert.Equal(535, snapshot.Rockets[1].X);
    }

    [Fact]
    public void ExitDropsTheRocketButRetainsItsLastPathForOneTick()
    {
        var state = new BattleState(MotionStepTests.WithSecondRow(BattleStateTests.CreateReady()));
        state.Orders.OpenTick(1);
        Submit(state, new Fire());
        Submit(state, new Turn(180));
        state.Advance(1);
        state.Ships[0] = state.Ships[0] with { IsActive = false };
        var second = state.Advance(2);
        Assert.False(second.Ships[0].IsActive);
        Assert.Equal(30, Assert.Single(second.Rockets).X);
        Assert.Equal(BattleEventKind.BattleContinues, second.Events[^1].Kind);
        var third = state.Advance(3);
        var last = state.Advance(4);
        Assert.Empty(last.Rockets);
        var path = Assert.Single(last.RocketPaths);
        Assert.True(path.Exited);
        Assert.Equal(Assert.Single(third.Rockets), path.Start);
        Assert.Equal(5, path.Start.X);
        Assert.Equal(0, path.End.X);
        Assert.Equal(0.2, path.EndFraction);
        Assert.Same(last, state.Advance(4));
        Assert.Empty(state.Advance(5).RocketPaths);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FactoryOrLateRuleRefusalDiscardsTheShotAndPreservesTheTurn(bool refuseCreation)
    {
        var ready = BattleStateTests.CreateReady();
        var commands = new Restricted(refuseCreation);
        var blocked = new BattleState(ready, commands);
        var free = new BattleState(ready);
        foreach (var state in new[] { blocked, free })
        {
            state.Orders.OpenTick(1);
            Submit(state, new Turn(90));
            Submit(state, new Fire());
        }
        var result = blocked.Advance(1);
        Assert.Equal(90, result.Ships[0].HeadingDegrees);
        Assert.Empty(result.Rockets);
        Assert.Empty(result.RocketPaths);
        Assert.Equal(BattleEventKind.OrderRejected, result.Events[1].Kind);
        Assert.Equal(OrderRejectionReason.CommandRejected, result.Events[1].Reason);
        Assert.Same(result, blocked.Advance(1));
        Assert.Equal(refuseCreation ? 0 : 1, commands.Checks);
        Assert.Single(free.Advance(1).Rockets);
    }

    [Fact]
    public void InvalidSuccessDuringSecondLaunchAbortsTheWholeStep()
    {
        var state = new BattleState(BattleStateTests.CreateReady(), new BrokenCommands());
        state.Orders.OpenTick(1);
        Submit(state, new Fire());
        var other = Submit(state, new Fire(), 1);
        Assert.Throws<InvalidOperationException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
        Assert.Empty(state.CurrentSnapshot.Rockets);
        Assert.Equal(OrderStatus.Closed, state.Orders.Bind(other.PlayerId).Submit(other).Status);
    }

    private sealed class BrokenCommands : MotionCommands
    {
        public override ICommand Fire(IWeapon target, RocketId id) =>
            target.X > 500 ? new CompositeCommand() : base.Fire(target, id);
    }

    private sealed class EmptyFactory : RocketFactory
    {
        public override RocketSnapshot? Create(RocketId id, IWeapon weapon) => null;
    }

    private sealed class Restricted(bool refuseCreation) : MotionCommands, ICommand
    {
        internal int Checks { get; private set; }
        public override ICommand Fire(IWeapon target, RocketId id) => new CompositeCommand(
            refuseCreation ? new FireCommand(target, id, new EmptyFactory()) : base.Fire(target, id), this);
        public bool Execute()
        {
            Checks++;
            return false;
        }
    }
}
