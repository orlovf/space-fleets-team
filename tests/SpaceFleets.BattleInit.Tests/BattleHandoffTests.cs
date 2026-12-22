using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleHandoffTests
{
    private readonly BattleClock clock = new();
    private readonly BattleCreated battle = CreateBattle();
    private readonly BattleInitializer registry;
    private readonly List<string> stages = new();
    private readonly List<ProbeBot> bots = new();
    private readonly BotCatalog catalog;
    private readonly WorldSetup world;
    private readonly BattleScopeFactory factory;
    private readonly Starter unexpected = new(_ => throw new Xunit.Sdk.XunitException("Unexpected Start"));

    public BattleHandoffTests()
    {
        registry = new BattleInitializer(clock, new TestSink(_ => Assert.Fail()));
        catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [new BotRef("bot", "v1")] = () =>
            {
                var bot = new ProbeBot();
                bots.Add(bot);
                return bot;
            }
        }, (_, stage) => stages.Add(stage.ToString()));
        world = new WorldSetup(_ =>
        {
            AssertClosed();
            stages.Add("World");
        });
        factory = Factory((scope, snapshot) =>
        {
            catalog.Register(scope, snapshot);
            world.Register(scope, snapshot);
        });
    }

    [Fact]
    public void OneClosedSessionIsOfferedAndOnlyTheReceiverDisposesAfterAcceptance()
    {
        var id = Prepare();
        BattleSession? received = null;
        var starter = new Starter(session =>
        {
            stages.Add("Start");
            Assert.False(session.OrdersOpen);
            AssertClosed();
            Assert.Equal(0, session.InitialTick);
            Assert.Same(battle, session.World.Battle);
            Assert.Equal(battle.SelectedProfile, session.World.Battle.SelectedProfile);
            Assert.Equal(6, session.World.Ships.Length);
            Assert.Same(session.World, session.Scope.Resolve(WorldSetup.World));
            Assert.Equal(2, session.Bindings.Length);
            for (var i = 0; i < 2; i++)
            {
                Assert.Same(bots[i], session.Bindings[i].Bot);
                Assert.Same(bots[i].Context, session.Bindings[i].Context);
                Assert.Equal(battle.Participants[i].FleetId, session.Bindings[i].Context.FleetId);
            }
            Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, unexpected));
            received = session;
            return true;
        });

        Assert.True(registry.PrepareAndStart(id, factory, starter));
        var owned = Assert.IsType<BattleSession>(received);
        Assert.True(owned.OrdersOpen);
        Assert.Equal(new[] { "Created", "Bound", "World", "Start" }, stages);
        Assert.Equal(BattlePhase.HandedOff, registry.GetPhase(id));
        for (var i = 0; i < 2; i++)
        {
            var context = owned.Bindings[i].Context;
            Assert.Null(context.ProbeOrder(context.FleetId));
            Assert.Equal(OrderRejection.ForeignFleet, context.ProbeOrder(battle.Participants[1 - i].FleetId));
            Assert.Equal(0, bots[i].Disposals);
        }
        owned.Dispose();
        owned.Dispose();
        Assert.False(owned.OrdersOpen);
        AssertClosed();
        Assert.All(bots, bot => Assert.Equal(1, bot.Disposals));
        Assert.Throws<ObjectDisposedException>(() => owned.Scope.Resolve(WorldSetup.World));
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, starter));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RejectionOrExceptionClosesAndReleasesWithoutRetry(bool throws)
    {
        var id = Prepare();
        var error = new FormatException("receiver");
        var starter = new Starter(session =>
        {
            Assert.False(session.OrdersOpen);
            AssertClosed();
            if (throws)
                throw error;
            return false;
        });
        if (throws)
            Assert.Same(error, Assert.Throws<FormatException>(() => registry.PrepareAndStart(id, factory, starter)));
        else
            Assert.False(registry.PrepareAndStart(id, factory, starter));

        AssertClosed();
        Assert.All(bots, bot => Assert.Equal(1, bot.Disposals));
        clock.Now = battle.ConnectDeadline;
        registry.Expire();
        Assert.Equal(id, registry.Accept(battle with { }));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, unexpected));
    }

    [Fact]
    public void BothReceiverAndCleanupErrorsSurviveRollback()
    {
        var id = Prepare();
        var starter = new Starter(_ =>
        {
            bots[1].CleanupFailure = new FormatException("cleanup");
            throw new NotSupportedException("receiver");
        });
        var error = Assert.Throws<AggregateException>(() => registry.PrepareAndStart(id, factory, starter));
        Assert.Collection(error.Flatten().InnerExceptions,
            e => Assert.IsType<NotSupportedException>(e), e => Assert.IsType<FormatException>(e));
        Assert.All(bots, bot => Assert.Equal(1, bot.Disposals));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
    }

    [Fact]
    public void PrematureDisposalCannotReopenAClosedSession()
    {
        var id = Prepare();
        var starter = new Starter(session =>
        {
            session.Dispose();
            return true;
        });
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, starter));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        AssertClosed();
        Assert.All(bots, bot => Assert.Equal(1, bot.Disposals));
    }

    [Fact]
    public void WaitingAndCancelledBattlesNeverReachTheReceiver()
    {
        var id = registry.Accept(battle);
        Assert.Throws<ArgumentNullException>(() => registry.PrepareAndStart(id, factory, null!));
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, unexpected));
        var timed = new BattleInitializer(clock, new TestSink(_ => { }));
        timed.Accept(battle);
        clock.Now = battle.ConnectDeadline;
        timed.Expire();
        Assert.Throws<InvalidOperationException>(() => timed.PrepareAndStart(id, factory, unexpected));
        Assert.Empty(bots);
    }

    [Fact]
    public void MissingWorldDoesNotLeakBoundBots()
    {
        var id = Prepare();
        Assert.Throws<KeyNotFoundException>(() => registry.PrepareAndStart(id, Factory(catalog.Register), unexpected));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        AssertClosed();
        Assert.All(bots, bot => Assert.Equal(1, bot.Disposals));
    }

    [Theory]
    [InlineData("scope", 0)]
    [InlineData("create", 1)]
    [InlineData("bind", 2)]
    [InlineData("world", 2)]
    public void PreparationFailureNeverCallsStart(string stage, int created)
    {
        var id = Prepare();
        var error = new FormatException(stage);
        var failing = Factory((scope, snapshot) =>
        {
            if (stage == "scope")
                throw error;
            catalog.Register(scope, snapshot);
            world.Register(scope, snapshot);
            scope.Override(BotCatalog.Factory, () => _ =>
            {
                if (stage == "create" && bots.Count == 1)
                    throw error;
                var bot = new ProbeBot { BindFailure = stage == "bind" && bots.Count == 1 ? error : null };
                bots.Add(bot);
                return bot;
            });
            if (stage == "world")
                scope.Override(WorldSetup.Factory, () => _ => throw error);
        });
        Assert.Same(error, Assert.Throws<FormatException>(() => registry.PrepareAndStart(id, failing, unexpected)));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        Assert.Equal(created, bots.Count);
        Assert.All(bots, bot => Assert.Equal(1, bot.Disposals));
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, factory, unexpected));
    }

    [Theory]
    [InlineData("world")]
    [InlineData("settings")]
    [InlineData("empty")]
    [InlineData("foreign")]
    [InlineData("battle")]
    [InlineData("player")]
    public void InconsistentAssemblyIsRejectedBeforeStart(string fault)
    {
        var id = Prepare();
        using var other = factory.Create(battle);
        var invalid = Factory((scope, snapshot) =>
        {
            var source = fault switch
            {
                "battle" => snapshot with { BattleId = CreateBattle().BattleId },
                "player" => snapshot with { Participants = [snapshot.Participants[1], snapshot.Participants[0]] },
                _ => snapshot
            };
            catalog.Register(scope, source);
            world.Register(scope, snapshot);
            switch (fault)
            {
                case "world":
                    scope.Override(WorldSetup.World, () => BattleWorld.Create(CreateBattle(), registry.SetupOptions));
                    break;
                case "settings":
                    scope.Override(WorldSetup.World, () => BattleWorld.Create(snapshot, new BattleSetupOptions(Seed: 9)));
                    break;
                case "empty":
                    scope.Override(BotCatalog.Bindings, () => ImmutableArray<BotBinding>.Empty);
                    break;
                case "foreign":
                    scope.Override(BotCatalog.Bindings, () => other.Resolve(BotCatalog.Bindings));
                    break;
            }
        });
        Assert.Throws<InvalidOperationException>(() => registry.PrepareAndStart(id, invalid, unexpected));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        AssertClosed();
        Assert.Equal(0, bots[0].Disposals);
    }

    private BattleId Prepare()
    {
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[1].PlayerId));
        return id;
    }

    private void AssertClosed()
    {
        foreach (var bot in bots)
            Assert.Equal(OrderRejection.Closed, bot.Context.ProbeOrder(bot.Context.FleetId));
    }

    private static BattleScopeFactory Factory(Action<BattleScope, BattleCreated> configure) =>
        new(configure, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>
        {
            [("fuel", 1)] = (_, _) => { }
        });

    private sealed class Starter(Func<BattleSession, bool> start) : IBattleStarter
    {
        public bool Start(BattleSession session) => start(session);
    }

    private sealed class ProbeBot : IBattleBot
    {
        private BotContext? context;
        public BotContext Context => Assert.IsType<BotContext>(context);
        public int Disposals { get; private set; }
        public Exception? BindFailure { get; init; }
        public Exception? CleanupFailure { get; set; }

        public void Bind(BotContext context)
        {
            Assert.Equal(OrderRejection.Closed, context.ProbeOrder(context.FleetId));
            this.context = context;
            if (BindFailure is not null)
                throw BindFailure;
        }

        public void Dispose()
        {
            Disposals++;
            if (context is not null)
                Assert.Equal(OrderRejection.Closed, context.ProbeOrder(context.FleetId));
            if (CleanupFailure is not null)
                throw CleanupFailure;
        }
    }
}
