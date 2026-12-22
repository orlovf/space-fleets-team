using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class SessionTests
{
    [Fact]
    public void TwoApplicationsReachOneSessionWithPinnedProfileBotsAndFleets()
    {
        var flow = new BattleFlow();
        var options = new BattleSetupOptions(Seed: 42);
        flow.Initializer.SetupOptions = options;
        var battle = flow.CreateBattle();
        var id = battle.BattleId;
        Assert.Equal(battle, Assert.Single(flow.Matchmaking.GetPendingBattles()));
        flow.Deliver(battle);
        Assert.Empty(flow.Matchmaking.GetPendingBattles());
        flow.ConnectBoth(battle);
        flow.AssertBusy(battle);

        var receiver = new Receiver();
        using var session = Start(flow, id, receiver);
        Assert.Equal(new[] { "Created", "Bound", "World" }, flow.Stages);
        Assert.Equal(0, session.InitialTick);
        Assert.Equal(battle, session.World.Battle);
        Assert.Equal(BattleFlow.Limited, session.World.Battle.SelectedProfile);
        Assert.Equal(options, session.World.Options);
        Assert.Equal(6, session.World.Ships.Length);
        Assert.Equal(2, session.Bindings.Length);
        Assert.Equal(2, flow.Bots.Count);
        for (var side = 0; side < 2; side++)
        {
            var owner = battle.Participants[side];
            var binding = session.Bindings[side];
            Assert.Equal(owner.Bot, flow.Bots[side].Reference);
            Assert.Same(flow.Bots[side].Bot, binding.Bot);
            Assert.Same(binding.Context, flow.Bots[side].Bot.Context);
            Assert.Equal(id, binding.Context.BattleId);
            Assert.Equal(owner.PlayerId, binding.Context.PlayerId);
            Assert.Equal(owner.Bot, binding.Context.Bot);
            Assert.Equal(owner.FleetId, binding.Context.FleetId);
            Assert.Null(binding.Context.ProbeOrder(owner.FleetId));
            Assert.Equal(OrderRejection.ForeignFleet, binding.Context.ProbeOrder(battle.Participants[1 - side].FleetId));
            for (var number = 1; number <= 3; number++)
            {
                var expected = new ShipSnapshot(new ShipId(owner.FleetId, number), owner.PlayerId,
                    side == 0 ? 150 : 850, 150 * number, side == 0 ? 0 : 180, 0, 20, true, 5);
                Assert.Equal(expected, session.World.Ships[side * 3 + number - 1]);
            }
        }

        flow.Now = battle.ConnectDeadline;
        flow.Initializer.Expire();
        flow.AssertBusy(battle);
        Assert.True(session.OrdersOpen);
        session.Dispose();
        Assert.All(flow.Bots, pair => Assert.Null(pair.Bot.Context));
        Assert.False(session.OrdersOpen);
        // Disposing resources is not a terminal game result.
        flow.AssertBusy(battle);
        Assert.Throws<InvalidOperationException>(() => flow.Initializer.PrepareAndStart(id, flow.Factory, receiver));
        Assert.Equal(1, receiver.Calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LostAcknowledgementPreservesConnectionAndRetryDoesNotRepeatPreparation(bool retryAfterStart)
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle();
        var id = battle.BattleId;
        var delivery = new LoseFirstResponse(flow.Initializer);
        var failed = flow.Matchmaking.DeliverBattle(id, delivery);
        Assert.Equal(BattleDeliveryStatus.Failed, failed.Status);
        Assert.IsType<TimeoutException>(failed.Error);
        Assert.Equal(battle, Assert.Single(flow.Matchmaking.GetPendingBattles()));
        Assert.Equal(ConnectionResult.Connected, flow.Initializer.Connect(id, battle.Participants[0].PlayerId));

        flow.Now = battle.ConnectDeadline.AddTicks(-1);
        if (!retryAfterStart)
            Assert.Equal(BattleDeliveryStatus.Delivered, flow.Matchmaking.DeliverBattle(id, delivery).Status);
        Assert.Equal(battle.ConnectDeadline, flow.Initializer.GetBattle(id)!.ConnectDeadline);
        Assert.Equal(ConnectionResult.Started, flow.Initializer.Connect(id, battle.Participants[1].PlayerId));
        var receiver = new Receiver();
        using var session = Start(flow, id, receiver);

        if (retryAfterStart)
        {
            flow.Now = battle.ConnectDeadline;
            Assert.Equal(BattleDeliveryStatus.Delivered, flow.Matchmaking.DeliverBattle(id, delivery).Status);
        }
        Assert.Empty(flow.Matchmaking.GetPendingBattles());
        Assert.Equal(BattleDeliveryStatus.AlreadyDelivered, flow.Matchmaking.DeliverBattle(id, delivery).Status);
        Assert.Equal(2, delivery.Calls);
        Assert.Equal(id, flow.Initializer.Accept(battle with { }));
        Assert.Throws<BattleConflictException>(() =>
            flow.Initializer.Accept(battle with { SelectedProfile = BattleFlow.Free }));
        Assert.Equal(battle, flow.Initializer.GetBattle(id));
        Assert.Throws<InvalidOperationException>(() => flow.Initializer.PrepareAndStart(id, flow.Factory, receiver));
        Assert.Equal(1, receiver.Calls);
        Assert.Equal(2, flow.Bots.Count);
        Assert.True(session.OrdersOpen);
        flow.AssertBusy(battle);
    }

    [Fact]
    public async Task SecondBattleCanStartWhileFirstIsOfferedAndBothStayIndependent()
    {
        var flow = new BattleFlow();
        var limited = flow.CreateBattle();
        var free = flow.CreateBattle(3, limited: false);
        flow.Deliver(limited);
        flow.ConnectBoth(limited);
        var timeout = TimeSpan.FromSeconds(10);
        using var release = new ManualResetEventSlim();
        var offered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var waiting = new Receiver(beforeAccept: () =>
        {
            offered.SetResult();
            if (!release.Wait(timeout + timeout))
                throw new TimeoutException("First receiver was not released.");
        });
        var first = Task.Run(() => Start(flow, limited.BattleId, waiting));
        BattleSession second;
        try
        {
            await offered.Task.WaitAsync(timeout);
            second = await Task.Run(() =>
            {
                flow.Deliver(free);
                flow.ConnectBoth(free);
                return Start(flow, free.BattleId, new Receiver());
            }).WaitAsync(timeout);
        }
        finally
        {
            release.Set();
        }
        using var b = second;
        using var a = await first.WaitAsync(timeout);
        Assert.NotSame(a.Scope, b.Scope);
        Assert.Equal(BattleFlow.Limited, a.World.Battle.SelectedProfile);
        Assert.Equal(BattleFlow.Free, b.World.Battle.SelectedProfile);
        Assert.All(a.World.Ships, ship => Assert.Equal(5, ship.Fuel));
        Assert.All(b.World.Ships, ship => Assert.Null(ship.Fuel));
        Assert.Empty(a.Bindings.Select(p => p.Bot).Intersect(b.Bindings.Select(p => p.Bot)));
        Assert.Empty(a.World.Ships.Select(s => s.Id).Intersect(b.World.Ships.Select(s => s.Id)));

        a.Dispose();
        Assert.False(a.OrdersOpen);
        Assert.True(b.OrdersOpen);
        Assert.Same(b.World, b.Scope.Resolve(WorldSetup.World));
        Assert.All(b.Bindings, binding =>
        {
            Assert.Same(binding.Context, Assert.IsType<LocalTestBot>(binding.Bot).Context);
            Assert.Null(binding.Context.ProbeOrder(binding.Context.FleetId));
        });
        flow.AssertBusy(free);
    }

    [Theory]
    [InlineData("bot", 1)]
    [InlineData("world", 2)]
    [InlineData("refused", 2)]
    [InlineData("exception", 2)]
    public void FailedPreparationDisposesResourcesButKeepsBothBattleSlots(string stage, int created)
    {
        var error = new FormatException(stage);
        var notifications = 0;
        var flow = new BattleFlow(service => new Sink(message =>
        {
            notifications++;
            service.Submit(message);
        }), secondBot: () => stage == "bot" ? throw error : new LocalTestBot());
        if (stage == "world")
            flow.Initializer.SetupOptions = new BattleSetupOptions(SideInset: 1);
        var battle = flow.CreateBattle();
        var id = battle.BattleId;
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var receiver = new Receiver(stage == "exception" ? error : null, accept: false);
        bool Transfer() => flow.Initializer.PrepareAndStart(id, flow.Factory, receiver);

        if (stage == "refused")
            Assert.False(Transfer());
        else if (stage == "world")
            Assert.Throws<ArgumentException>(() => Transfer());
        else
            Assert.Same(error, Assert.Throws<FormatException>(() => Transfer()));

        Assert.Null(receiver.Session);
        Assert.Equal(created, flow.Bots.Count);
        Assert.All(flow.Bots, item => Assert.Throws<ObjectDisposedException>(() => item.Bot.Bind(null!)));
        flow.Now = battle.ConnectDeadline;
        flow.Initializer.Expire();
        Assert.Equal(id, flow.Initializer.Accept(battle with { }));
        Assert.Equal(BattlePhase.PreparationFailed, flow.Initializer.GetPhase(id));
        Assert.Throws<InvalidOperationException>(() => Transfer());
        Assert.Equal(stage is "bot" or "world" ? 0 : 1, receiver.Calls);
        Assert.Equal(0, notifications);
        flow.AssertBusy(battle);
    }

    private static BattleSession Start(BattleFlow flow, BattleId id, Receiver receiver)
    {
        Assert.True(flow.Initializer.PrepareAndStart(id, flow.Factory, receiver));
        Assert.Equal(BattlePhase.HandedOff, flow.Initializer.GetPhase(id));
        var session = Assert.IsType<BattleSession>(receiver.Session);
        Assert.True(session.OrdersOpen);
        return session;
    }

    private sealed class Receiver(Exception? error = null, bool accept = true, Action? beforeAccept = null) : IBattleStarter
    {
        internal BattleSession? Session { get; private set; }
        internal int Calls { get; private set; }

        public bool Start(BattleSession session)
        {
            Calls++;
            Assert.False(session.OrdersOpen);
            Assert.All(session.Bindings, binding =>
                Assert.Equal(OrderRejection.Closed, binding.Context.ProbeOrder(binding.Context.FleetId)));
            if (error is not null)
                throw error;
            if (accept)
            {
                beforeAccept?.Invoke();
                Session = session;
            }
            return accept;
        }
    }

    private sealed class LoseFirstResponse(IBattleInitializer target) : IBattleInitializer
    {
        internal int Calls { get; private set; }

        public BattleId Accept(BattleCreated battle)
        {
            var id = target.Accept(battle);
            if (++Calls == 1)
                throw new TimeoutException("Acknowledgement lost after Accept.");
            return id;
        }
    }
}
