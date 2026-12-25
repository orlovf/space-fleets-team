using System;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class OrderIntakeTests
{
    [Fact]
    public void BoundSidesShareTickButCannotSubmitOrReadReceiptsForEachOther()
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle(limited: false);
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var receiver = new Receiver();
        Assert.True(flow.Initializer.PrepareAndStart(battle.BattleId, flow.Factory, receiver));
        using var session = Assert.IsType<BattleSession>(receiver.Session);
        Assert.True(session.OrdersOpen);

        var state = new BattleState(BattleReadyMapper.FromWorld(session.World));
        var first = session.Bindings[0].Context;
        var second = session.Bindings[1].Context;
        IOrderSink left = state.Orders.Bind(first.PlayerId);
        IOrderSink right = state.Orders.Bind(second.PlayerId);
        var sharedId = Guid.NewGuid();
        ShipOrder FireFor(BotContext side) => new(side.BattleId, side.PlayerId, side.FleetId,
            new ShipId(side.FleetId, 1), sharedId, 1, new Fire());
        var a = FireFor(first);
        var b = FireFor(second);

        Assert.Equal(OrderStatus.Closed, left.Submit(a).Status);
        state.Orders.OpenTick(1);
        Assert.Equal(OrderStatus.Rejected, left.Submit(b).Status);
        Assert.Equal(OrderStatus.Accepted, right.Submit(b).Status);
        Assert.Equal(OrderStatus.Rejected, left.Submit(b).Status);
        Assert.Equal(OrderStatus.Accepted, left.Submit(a).Status);
        Assert.Equal(OrderStatus.Accepted, right.Submit(b with { Action = new Fire() }).Status);

        var batch = state.Orders.CloseTick(1);
        Assert.Equal(new[] { a, b }, batch.Orders);
        state.Orders.Close();
        Assert.Equal(OrderStatus.Closed, left.Submit(a).Status);
        Assert.Equal(OrderStatus.Closed, right.Submit(b).Status);
        Assert.Equal(new BattleSnapshot(battle.BattleId, 0, session.World.Ships), state.InitialSnapshot);
        Assert.True(session.OrdersOpen);
        flow.AssertBusy(battle);
    }

    private sealed class Receiver : IBattleStarter
    {
        internal BattleSession? Session { get; private set; }

        public bool Start(BattleSession session)
        {
            Assert.False(session.OrdersOpen);
            Session = session;
            return true;
        }
    }
}
