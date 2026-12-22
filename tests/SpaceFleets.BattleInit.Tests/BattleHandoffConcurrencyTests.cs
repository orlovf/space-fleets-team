using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleHandoffConcurrencyTests
{
    private readonly BattleClock clock = new();
    private readonly BattleInitializer registry;
    private readonly BattleScopeFactory factory;

    public BattleHandoffConcurrencyTests()
    {
        registry = new BattleInitializer(clock, new TestSink(_ => Assert.Fail()));
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [new BotRef("bot", "v1")] = () => new LocalTestBot()
        });
        var world = new WorldSetup();
        factory = new BattleScopeFactory((scope, battle) =>
        {
            bots.Register(scope, battle);
            world.Register(scope, battle);
        }, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>> { [("fuel", 1)] = (_, _) => { } });
    }

    [Fact]
    public async Task ConcurrentCallsAndReplaysTransferOneSessionOnly()
    {
        var battle = ConnectBoth();
        var id = battle.BattleId;
        var accepted = new ConcurrentQueue<BattleSession>();
        var starter = new Starter(accepted.Enqueue);
        var attempts = await StartTogether(Enumerable.Repeat(id, 8).ToArray(), battleId =>
        {
            try
            {
                Assert.True(registry.PrepareAndStart(battleId, factory, starter));
                return true;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        });

        Assert.Single(attempts, started => started);
        using var session = Assert.Single(accepted);
        Assert.Equal(id, registry.Accept(battle with { }));
        Assert.Equal(ConnectionResult.Duplicate, registry.Connect(id, battle.Participants[0].PlayerId));
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, starter));
        Assert.Throws<InvalidOperationException>(() => registry.CreateScope(id, factory));
        Assert.Single(accepted);
        Assert.Equal(BattlePhase.HandedOff, registry.GetPhase(id));
        Assert.True(session.OrdersOpen);
        Assert.Same(session.World, session.Scope.Resolve(WorldSetup.World));
    }

    [Fact]
    public async Task PendingStartKeepsItsInputClosedWithoutBlockingOtherBattles()
    {
        var first = ConnectBoth();
        var id = first.BattleId;
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource<BattleSession>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var starter = new Starter(session =>
        {
            entered.SetResult(session);
            if (!release.Wait(TimeSpan.FromSeconds(20)))
                throw new TimeoutException("The receiver was not released.");
        });
        var pending = Task.Run(() => registry.PrepareAndStart(id, factory, starter));
        try
        {
            var closed = await entered.Task.WaitAsync(timeout);
            await Task.Run(() =>
            {
                Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
                Assert.Equal(id, registry.Accept(first));
                Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, starter));
                var other = ConnectBoth();
                BattleSession? received = null;
                var second = new Starter(session => received = session);
                Assert.True(registry.PrepareAndStart(other.BattleId, factory, second));
                using var open = Assert.IsType<BattleSession>(received);
                clock.Now = first.ConnectDeadline;
                registry.Expire();
                Assert.Equal(BattlePhase.HandedOff, registry.GetPhase(other.BattleId));
                Assert.True(open.OrdersOpen);
                Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
                Assert.False(closed.OrdersOpen);
                foreach (var binding in closed.Bindings)
                    Assert.Equal(OrderRejection.Closed, binding.Context.ProbeOrder(binding.Context.FleetId));
            }).WaitAsync(timeout);
        }
        finally
        {
            release.Set();
            Assert.True(await pending.WaitAsync(timeout));
        }
        using var accepted = await entered.Task.WaitAsync(timeout);
        Assert.True(accepted.OrdersOpen);
        Assert.Equal(BattlePhase.HandedOff, registry.GetPhase(id));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    [InlineData(null)]
    public void InterruptedCompletionDoesNotWaitForAnotherAccept(bool? decision)
    {
        var timeout = TimeSpan.FromSeconds(5);
        using var offered = new ManualResetEventSlim();
        using var held = new ManualResetEventSlim();
        var time = new CallbackClock();
        var initializer = new BattleInitializer(time, new TestSink(_ => Assert.Fail()));
        var battle = CreateBattle();
        var id = initializer.Accept(battle);
        foreach (var player in battle.Participants)
            initializer.Connect(id, player.PlayerId);

        BattleSession? observed = null;
        var failure = new FormatException("receiver");
        var starter = new InterruptingStarter(session =>
        {
            observed = session;
            offered.Set();
            if (!held.Wait(timeout))
                throw new TimeoutException("The other Accept did not enter the registry.");
            // Interrupt the next blocking wait, on a dedicated thread only.
            Thread.CurrentThread.Interrupt();
            return decision ?? throw failure;
        });
        bool? result = null;
        Exception? error = null;
        var worker = new Thread(() =>
        {
            try
            {
                result = initializer.PrepareAndStart(id, factory, starter);
            }
            catch (Exception caught)
            {
                error = caught;
            }
        })
        { IsBackground = true };
        worker.Start();
        Assert.True(offered.Wait(timeout));
        var completedInsideAccept = false;
        time.OnRead = () =>
        {
            held.Set();
            completedInsideAccept = worker.Join(timeout);
        };
        initializer.Accept(CreateBattle());
        Assert.True(worker.Join(timeout));
        using var session = Assert.IsType<BattleSession>(observed);
        var accepted = decision == true;
        Assert.Equal(accepted ? BattlePhase.HandedOff : BattlePhase.PreparationFailed, initializer.GetPhase(id));
        Assert.Equal(accepted, session.OrdersOpen);
        foreach (var binding in session.Bindings)
        {
            var bot = Assert.IsType<LocalTestBot>(binding.Bot);
            Assert.Same(accepted ? binding.Context : null, bot.Context);
            Assert.Equal(accepted ? null : OrderRejection.Closed, binding.Context.ProbeOrder(binding.Context.FleetId));
        }
        Assert.Same(decision.HasValue ? null : failure, error);
        Assert.Equal(decision, result);
        Assert.True(completedInsideAccept);
        Assert.Throws<InvalidOperationException>(() => initializer.PrepareAndStart(id, factory, starter));
        session.Dispose();
        Assert.Equal(accepted ? BattlePhase.HandedOff : BattlePhase.PreparationFailed, initializer.GetPhase(id));
    }

    private sealed class CallbackClock : TimeProvider
    {
        internal Action? OnRead { get; set; }

        public override DateTimeOffset GetUtcNow()
        {
            OnRead?.Invoke();
            return DateTimeOffset.UnixEpoch;
        }
    }

    private sealed class InterruptingStarter(Func<BattleSession, bool> start) : IBattleStarter
    {
        public bool Start(BattleSession session) => start(session);
    }

    private BattleCreated ConnectBoth()
    {
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        Assert.Equal(ConnectionResult.Connected, registry.Connect(id, battle.Participants[0].PlayerId));
        Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[1].PlayerId));
        return battle;
    }

    private sealed class Starter(Action<BattleSession> receive) : IBattleStarter
    {
        public bool Start(BattleSession session)
        {
            receive(session);
            return true;
        }
    }
}
