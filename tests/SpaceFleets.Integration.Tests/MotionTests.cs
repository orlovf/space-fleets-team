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

            var step = moving.Advance(1);
            Assert.Equal(active.World.Ships[0] with { HeadingDegrees = 90, Speed = 50, Y = 155 }, step.Ships[0]);
            Assert.Equal(new[] { BattleEventKind.ShipTurned, BattleEventKind.MovementStarted, BattleEventKind.ObjectsMoved },
                step.Events.Select(e => e.Kind));
            Assert.Same(step, moving.Advance(1));
        }
        Assert.False(other.OrdersOpen);
        Assert.True(active.OrdersOpen);
        var next = moving.Advance(2);
        Assert.Equal(active.World.Ships[0] with { HeadingDegrees = 90, Speed = 50, Y = 160 }, next.Ships[0]);
        Assert.Equal(BattleEventKind.ObjectsMoved, Assert.Single(next.Events).Kind);
    }

    private static BattleState PrepareOrders(BattleSession session)
    {
        Assert.True(session.OrdersOpen);
        var state = new BattleState(BattleReadyMapper.FromWorld(session.World), session.Scope.Resolve(Commands));
        var owner = session.Bindings[0].Context;
        state.Orders.OpenTick(1);
        var sink = state.Orders.Bind(owner.PlayerId);
        foreach (var action in new ShipAction[] { new StartMove(), new Turn(90) })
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
