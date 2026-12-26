using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class MotionTests
{
    private static readonly Key<MotionCommands> Commands = new("motion.commands");

    [Theory]
    [InlineData(0)]
    [InlineData(1e-13)]
    [InlineData(1e-8)]
    [InlineData(-1e-8)]
    public void DiagonalFlightPreservesContactAndLocalExitTime(double margin)
    {
        var battle = new BattleFlow().CreateBattle(limited: false);
        var contactX = 150 + 400 / Math.Sqrt(2);
        // Keep the diagonal clear. With three rows the second enemy intercepts the rocket.
        var options = new BattleSetupOptions(Width: contactX + margin, ShipsPerFleet: 1);
        var world = BattleWorld.Create(battle, options);
        var state = new BattleState(BattleReadyMapper.FromWorld(world));
        var shooter = world.Ships[0];
        var sink = state.Orders.Bind(shooter.PlayerId);
        state.Orders.OpenTick(1);
        foreach (var action in new ShipAction[] { new Fire(), new Turn(45) })
        {
            var order = new ShipOrder(battle.BattleId, shooter.PlayerId, shooter.Id.FleetId,
                shooter.Id, Guid.NewGuid(), 1, action);
            Assert.Equal(OrderStatus.Accepted, sink.Submit(order).Status);
        }

        var rocket = Assert.Single(state.Advance(1).Rockets);
        for (var tick = 2; tick <= 15; tick++)
        {
            var step = state.Advance(tick);
            Assert.Equal(rocket, Assert.Single(step.RocketPaths).Start);
            rocket = Assert.Single(step.Rockets);
        }
        var last = state.Advance(16);
        Assert.Same(last, state.Advance(16));
        var path = Assert.Single(last.RocketPaths);
        Assert.Equal(rocket, path.Start);
        if (margin >= 0)
        {
            Assert.False(path.Exited);
            Assert.Equal(1, path.EndFraction);
            Assert.Equal(contactX, path.End.X, 11);
            Assert.Equal(path.End, Assert.Single(last.Rockets));
            last = state.Advance(17);
            var exit = Assert.Single(last.RocketPaths);
            Assert.Equal(path.End, exit.Start);
            path = exit;
        }
        Assert.True(path.Exited);
        Assert.Empty(last.Rockets);
        Assert.Equal(options.Width, path.End.X);
        Assert.Equal((margin < 0 ? 1 : 0) + margin * Math.Sqrt(2) / 25, path.EndFraction, 12);
        if (margin == 0)
            Assert.Equal(0, path.EndFraction);
        Assert.Empty(state.Advance(last.Tick + 1).RocketPaths);
    }

    [Fact]
    public void RejectedFirstDisplacementAndScopeCleanupDoNotAffectAnotherBattle()
    {
        var flow = new BattleFlow();
        var blocked = flow.CreateBattle(limited: false);
        var free = flow.CreateBattle(3, limited: false);
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [blocked.Participants[0].Bot] = () => new LocalTestBot(),
            [blocked.Participants[1].Bot] = () => new LocalTestBot()
        });
        var factory = new BattleScopeFactory((scope, battle) =>
        {
            bots.Register(scope, battle);
            new WorldSetup().Register(scope, battle);
            scope.Register(Commands, () => new MotionCommands());
            if (battle.BattleId == blocked.BattleId)
                scope.Override(Commands, () => new BlockedMotion());
        }, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>());

        BattleSession Start(BattleCreated battle)
        {
            flow.Deliver(battle);
            flow.ConnectBoth(battle);
            var receiver = new Receiver();
            Assert.True(flow.Initializer.PrepareAndStart(battle.BattleId, factory, receiver));
            return Assert.IsType<BattleSession>(receiver.Session);
        }

        using var active = Start(free);
        var other = Start(blocked);
        BattleState moving;
        using (other)
        {
            var rejected = PrepareOrders(other);
            moving = PrepareOrders(active);
            var denied = rejected.Advance(1);
            Assert.Equal(other.World.Ships[0] with { HeadingDegrees = 90 }, denied.Ships[0]);
            Assert.Equal(OrderRejectionReason.CommandRejected, denied.Events[1].Reason);
            Assert.Equal(BattleEventKind.OrderRejected, denied.Events[1].Kind);
            Assert.Same(denied, rejected.Advance(1));
            Assert.Equal(175, Assert.Single(denied.Rockets).Y);

            var step = moving.Advance(1);
            Assert.Equal(active.World.Ships[0] with { HeadingDegrees = 90, Speed = 50, Y = 155 }, step.Ships[0]);
            Assert.Equal(175, Assert.Single(step.Rockets).Y);
            Assert.Equal(new[] { BattleEventKind.ShipTurned, BattleEventKind.MovementStarted,
                BattleEventKind.ShipFired, BattleEventKind.ObjectsMoved, BattleEventKind.BattleContinues },
                step.Events.Select(e => e.Kind));
            Assert.Same(step, moving.Advance(1));
        }
        Assert.False(other.OrdersOpen);
        Assert.True(active.OrdersOpen);
        var next = moving.Advance(2);
        Assert.Equal(active.World.Ships[0] with { HeadingDegrees = 90, Speed = 50, Y = 160 }, next.Ships[0]);
        Assert.Equal(new[] { BattleEventKind.ObjectsMoved, BattleEventKind.BattleContinues },
            next.Events.Select(e => e.Kind));
        Assert.Equal(200, Assert.Single(next.Rockets).Y);
    }

    private static BattleState PrepareOrders(BattleSession session)
    {
        Assert.True(session.OrdersOpen);
        var state = new BattleState(BattleReadyMapper.FromWorld(session.World), session.Scope.Resolve(Commands));
        var owner = session.Bindings[0].Context;
        state.Orders.OpenTick(1);
        var sink = state.Orders.Bind(owner.PlayerId);
        foreach (var action in new ShipAction[] { new Fire(), new StartMove(), new Turn(90) })
        {
            var order = new ShipOrder(owner.BattleId, owner.PlayerId, owner.FleetId, session.World.Ships[0].Id,
                Guid.NewGuid(), 1, action);
            Assert.Equal(OrderStatus.Accepted, sink.Submit(order).Status);
        }
        return state;
    }

    private sealed class BlockedMotion : MotionCommands
    {
        public override ICommand Move(IMovable target, BattleWorldSettings field) =>
            new CompositeCommand(base.Move(target, field), new Reject());
    }

    private sealed class Reject : ICommand { public bool Execute() => false; }

    private sealed class Receiver : IBattleStarter
    {
        internal BattleSession? Session { get; private set; }
        public bool Start(BattleSession session) { Session = session; return true; }
    }
}
