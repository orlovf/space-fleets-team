using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class LocalBattleTests
{
    private sealed class Script(Func<BotContext, BattleSnapshot, ImmutableArray<ShipOrder>> decide) : IScenarioBot
    {
        internal BotContext Context { get; private set; } = null!;
        internal List<BattleSnapshot> Seen { get; } = new();
        internal int Disposals { get; private set; }

        public void Bind(BotContext context)
        {
            Assert.Equal(OrderRejection.Closed, context.ProbeOrder(context.FleetId));
            Context = context;
        }

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            Assert.Null(Context.ProbeOrder(Context.FleetId));
            Seen.Add(previous);
            return decide(Context, previous);
        }

        public void Dispose()
        {
            Assert.Equal(OrderRejection.Closed, Context.ProbeOrder(Context.FleetId));
            Disposals++;
        }
    }

    private static ShipOrder Order(BotContext context, BattleSnapshot previous, ShipAction action) =>
        new(context.BattleId, context.PlayerId, context.FleetId, new ShipId(context.FleetId, 1),
            Guid.NewGuid(), previous.Tick + 1, action);

    private static BattleCreated Connect(BattleFlow flow, int player = 1, bool limited = false)
    {
        var battle = flow.CreateBattle(player, limited);
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        return battle;
    }

    private static BotCatalog Bots(BattleCreated battle, Func<IBattleBot> left, Func<IBattleBot> right) =>
        new(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = left,
            [battle.Participants[1].Bot] = right
        });

    private static LocalBattle Start(BattleFlow flow, BattleCreated battle, BattleScopeFactory factory) =>
        Assert.IsType<LocalBattle>(LocalBattle.PrepareAndStart(flow.Initializer, battle.BattleId, factory, flow));

    [Fact]
    public void BothBindingsSeeExactlyTheSameCommittedSnapshotOnlyAfterHandOff()
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(SideInset: 120, ShipsPerFleet: 1);
        var battle = Connect(flow);
        var left = new Script((context, previous) => previous.Tick == 0 ? [Order(context, previous, new StartMove())] : []);
        var right = new Script((context, previous) => [Order(context, previous, new Turn(90))]);
        var factory = LocalBattleSetup.CreateFactory(Bots(battle, () => left, () => right));
        using var game = Start(flow, battle, factory);
        var initial = game.CurrentSnapshot;
        Assert.Equal(0, initial.Tick);
        Assert.Equal(120, initial.Ships[0].X);
        Assert.Equal(BattlePhase.HandedOff, flow.Initializer.GetPhase(battle.BattleId));
        Assert.Null(left.Context.ProbeOrder(left.Context.FleetId));
        Assert.Empty(game.LastReceipts);
        Assert.Throws<InvalidOperationException>(() => game.Advance(0));
        Assert.Throws<InvalidOperationException>(() => game.Advance(2));
        Assert.Empty(left.Seen);
        Assert.Empty(right.Seen);
        var first = game.Advance(1);
        Assert.Same(initial, Assert.Single(left.Seen));
        Assert.Same(initial, Assert.Single(right.Seen));
        Assert.Equal(125, first.Ships[0].X);
        Assert.Equal(270, first.Ships[1].HeadingDegrees);
        var receipts = game.LastReceipts;
        Assert.Same(first, game.Advance(1));
        Assert.Equal(receipts, game.LastReceipts);
        var second = game.Advance(2);
        Assert.Throws<InvalidOperationException>(() => game.Advance(1));
        Assert.Equal(130, second.Ships[0].X);
        Assert.Equal(0, second.Ships[1].HeadingDegrees);
        Assert.Empty(game.LastReceipts[0].Receipts);
        Assert.Single(game.LastReceipts[1].Receipts);
        foreach (var bot in new[] { left, right })
        {
            Assert.Equal(2, bot.Seen.Count);
            Assert.Same(first, bot.Seen[1]);
        }
        Assert.Equal(120, initial.Ships[0].X);
        game.Dispose();
        Assert.Equal(1, left.Disposals);
        Assert.Equal(1, right.Disposals);
        Assert.Equal(BattlePhase.HandedOff, flow.Initializer.GetPhase(battle.BattleId));
        Assert.Throws<ObjectDisposedException>(() => game.Advance(3));
        Assert.Same(second, game.CurrentSnapshot);
    }

    [Fact]
    public void ForgedSenderCannotUseTheOtherSideOrReserveItsOrderId()
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        var right = battle.Participants[1];
        var key = Guid.NewGuid();
        var leftBot = new Script((context, snapshot) =>
        {
            var forged = new ShipOrder(context.BattleId, right.PlayerId, right.FleetId,
                new ShipId(right.FleetId, 1), key, 1, new Fire());
            return [forged, forged with { PlayerId = context.PlayerId },
                Order(context, snapshot, new Turn(90)) with { BattleId = default },
                Order(context, snapshot, new StartMove())];
        });
        var rightBot = new Script((context, snapshot) => [Order(context, snapshot, new Turn(90)) with { OrderId = key }]);
        using var game = Start(flow, battle, LocalBattleSetup.CreateFactory(Bots(battle, () => leftBot, () => rightBot)));
        var tick = game.Advance(1);
        var denied = game.LastReceipts[0];
        Assert.Equal(leftBot.Context.PlayerId, denied.Sender);
        Assert.Equal(OrderRejectionReason.WrongPlayer, denied.Receipts[0].Reason);
        Assert.Equal(OrderRejectionReason.ForeignFleet, denied.Receipts[1].Reason);
        Assert.Equal(OrderRejectionReason.WrongBattle, denied.Receipts[2].Reason);
        Assert.Equal(OrderStatus.Accepted, denied.Receipts[3].Status);
        Assert.Equal(right.PlayerId, game.LastReceipts[1].Sender);
        Assert.Equal(OrderStatus.Accepted, Assert.Single(game.LastReceipts[1].Receipts).Status);
        Assert.Empty(tick.Rockets);
        Assert.Equal(155, tick.Ships[0].X);
        Assert.Equal(270, tick.Ships[3].HeadingDegrees);
        Assert.Equal(OrderRejectionReason.ForeignFleet,
            Assert.Single(tick.Events, e => e.Kind == BattleEventKind.OrderRejected).Reason);
    }

    [Fact]
    public void HostReceiptsStayWithTheBoundSenderAcrossReplayAndCleanup()
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(Width: 345, ShipsPerFleet: 1);
        var battle = Connect(flow);
        var id = battle.BattleId;
        var left = battle.Participants[0];
        var right = battle.Participants[1];
        var other = new BattleId(Guid.NewGuid());
        var fire = new ShipOrder(id, right.PlayerId, right.FleetId, new ShipId(right.FleetId, 1),
            Guid.NewGuid(), 2, new Fire());
        var first = new Script((context, previous) =>
        {
            var own = Order(context, previous, new Fire());
            return [own with { BattleId = other }, fire, own with { OrderId = Guid.Empty }];
        });
        var second = new Script((_, previous) => previous.Tick == 0 ? [] : [fire]);
        var factory = LocalBattleSetup.CreateFactory(Bots(battle, () => first, () => second));
        var host = new BattleHost(flow.Initializer, factory, flow.Matchmaking.Terminate, flow);
        Assert.True(host.PrepareAndStart(id));
        var one = host.Advance(id, 1);
        Assert.Empty(one.Rockets);
        Assert.DoesNotContain(one.Events, e => e.Kind == BattleEventKind.OrderRejected);
        var before = Assert.IsType<PlayerReceipts>(host.GetReceipts(id, 1, left.PlayerId));
        Assert.Equal(OrderRejectionReason.WrongPlayer, before.Receipts[1].Reason);
        Assert.Empty(host.GetReceipts(id, 1, right.PlayerId)!.Receipts);
        Assert.Same(one, host.Advance(id, 1));
        Assert.Same(before, host.GetReceipts(id, 1, left.PlayerId));
        var last = host.Advance(id, 2);
        Assert.Equal(right.FleetId, last.Result!.WinnerFleetId);
        Assert.DoesNotContain(last.Events, e => e.Kind == BattleEventKind.OrderRejected);
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, second.Disposals);
        Assert.All(battle.Participants, p => Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId)));

        var rejected = Assert.IsType<PlayerReceipts>(host.GetReceipts(id, 2, left.PlayerId));
        Assert.Equal(left.PlayerId, rejected.Sender);
        Assert.All(rejected.Receipts, r => Assert.Equal(OrderStatus.Rejected, r.Status));
        Assert.Collection(rejected.Receipts,
            r => Assert.Equal(OrderRejectionReason.WrongBattle, r.Reason),
            r => Assert.Equal(OrderRejectionReason.WrongPlayer, r.Reason),
            r => Assert.Equal(OrderRejectionReason.EmptyOrderId, r.Reason));
        Assert.Equal(fire, rejected.Receipts[1].Order);
        var accepted = Assert.IsType<PlayerReceipts>(host.GetReceipts(id, 2, right.PlayerId));
        Assert.Equal(right.PlayerId, accepted.Sender);
        Assert.Equal(new OrderReceipt(fire, OrderStatus.Accepted), Assert.Single(accepted.Receipts));
        Assert.Null(host.GetReceipts(other, 2, left.PlayerId));
        Assert.Null(host.GetReceipts(id, 2, default));
        Assert.Null(host.GetReceipts(id, 1, left.PlayerId));
        Assert.NotSame(before, rejected);
        Assert.Same(last, host.Advance(id, 2));
        host.DeliverPending();
        Assert.Same(rejected, host.GetReceipts(id, 2, left.PlayerId));
        Assert.Same(accepted, host.GetReceipts(id, 2, right.PlayerId));
        Assert.Equal(2, first.Seen.Count);
        Assert.Equal(2, second.Seen.Count);
    }

    [Fact]
    public void TerminalRepeatAndIdleBotDoNotPollOrMoveAgain()
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(ShipsPerFleet: 1);
        var battle = Connect(flow);
        var idle = new LocalTestBot();
        var script = new Script((c, s) => s.Tick == 0 ? [Order(c, s, new Fire())] : []);
        using var game = Start(flow, battle, LocalBattleSetup.CreateFactory(Bots(battle, () => script, () => idle)));
        for (var tick = 1; tick <= 28; tick++)
            game.Advance(tick);
        var last = game.CurrentSnapshot;
        Assert.Equal(BattleOutcome.Victory, last.Result!.Outcome);
        Assert.Equal(flow.Now, last.Result.CompletedAt);
        Assert.Equal(script.Context.FleetId, last.Result.WinnerFleetId);
        Assert.Same(last, game.Advance(28));
        Assert.Throws<InvalidOperationException>(() => game.Advance(29));
        Assert.Equal(28, script.Seen.Count);
        Assert.Empty(game.LastReceipts[1].Receipts);
        game.Dispose();
        Assert.Null(idle.Context);
        Assert.Same(last, game.CurrentSnapshot);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void LegacyFactoryCannotBypassProfileOrCommandSetup(bool fuel)
    {
        var flow = new BattleFlow();
        var battle = Connect(flow, limited: fuel);
        LocalBattle? Run() => LocalBattle.PrepareAndStart(flow.Initializer, battle.BattleId, flow.Factory);
        if (fuel)
            Assert.Null(Run());
        else
            Assert.Throws<KeyNotFoundException>(() => Run());
        Assert.Equal(BattlePhase.PreparationFailed, flow.Initializer.GetPhase(battle.BattleId));
        Assert.Equal(2, flow.Bots.Count);
        Assert.All(flow.Bots, entry => Assert.Null(entry.Bot.Context));
    }

    [Fact]
    public void ForeignFactoriesAreRejectedBeforeOpeningOrders()
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        var left = new Script((_, _) => []);
        var right = new Script((_, _) => []);
        var factory = LocalBattleSetup.CreateFactory(Bots(battle, () => left, () => right),
            (scope, _) => scope.Override(LocalBattleSetup.Rules,
                () => BattleRules.Build(BattleFlow.Free, new MotionCommands())));

        Assert.Null(LocalBattle.PrepareAndStart(flow.Initializer, battle.BattleId, factory));
        Assert.Equal(BattlePhase.PreparationFailed, flow.Initializer.GetPhase(battle.BattleId));
        Assert.All(new[] { left, right }, bot =>
        {
            Assert.Empty(bot.Seen);
            Assert.Equal(1, bot.Disposals);
        });
    }

    private sealed class UnsupportedBot : IBattleBot
    {
        public void Bind(BotContext context) { }
        public void Dispose() { }
    }

    [Fact]
    public void UnsupportedBindingReturnsOwnershipToInitializationWithoutPolling()
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        var first = new Script((_, _) => []);
        var factory = LocalBattleSetup.CreateFactory(Bots(battle, () => first, () => new UnsupportedBot()));
        Assert.Null(LocalBattle.PrepareAndStart(flow.Initializer, battle.BattleId, factory));
        Assert.Equal(BattlePhase.PreparationFailed, flow.Initializer.GetPhase(battle.BattleId));
        Assert.Empty(first.Seen);
        Assert.Equal(1, first.Disposals);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void IncompletePollCannotCommitOrRunAgain(bool oversized)
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(ShipsPerFleet: 1);
        var battle = Connect(flow);
        var first = new Script((c, s) => [Order(c, s, new StartMove())]);
        var second = new Script((c, s) => oversized
            ? Enumerable.Repeat(Order(c, s, new Fire()), 4).ToImmutableArray()
            : throw new ApplicationException());
        using var game = Start(flow, battle, LocalBattleSetup.CreateFactory(Bots(battle, () => first, () => second)));
        var before = game.CurrentSnapshot;
        if (oversized)
            Assert.Throws<ArgumentException>(() => game.Advance(1));
        else
            Assert.Throws<ApplicationException>(() => game.Advance(1));
        Assert.Throws<InvalidOperationException>(() => game.Advance(1));
        Assert.Same(before, game.CurrentSnapshot);
        Assert.Empty(game.LastReceipts);
        Assert.Single(first.Seen);
        Assert.Single(second.Seen);
    }

    private sealed class Reject : ICommand { public bool Execute() => false; }

    private sealed class FirstTickCommands : MotionCommands
    {
        private int moves;

        public override ICommand Move(IMovable target, BattleWorldSettings field) =>
            ++moves <= 2 ? base.Move(target, field) : new Reject();
    }

    [Fact]
    public void ConfiguredCommandsKeepIndependentCountersAfterOtherBattleDisposes()
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(ShipsPerFleet: 1, InitialSpeed: 10);
        var first = Connect(flow);
        var second = Connect(flow, 3);
        var bots = Bots(first, () => new LocalTestBot(), () => new LocalTestBot());
        var factory = LocalBattleSetup.CreateFactory(bots, (scope, _) =>
            scope.Override(LocalBattleSetup.Commands, () => new FirstTickCommands()));

        using var left = Start(flow, first, factory);
        using var right = Start(flow, second, factory);
        Assert.Equal(151, left.Advance(1).Ships[0].X);
        left.Dispose();

        var moved = right.Advance(1);
        Assert.Equal(151, moved.Ships[0].X);
        Assert.Equal(849, moved.Ships[1].X);
        var blocked = right.Advance(2);
        Assert.Equal(moved.Ships.AsSpan(), blocked.Ships.AsSpan());
        Assert.Equal(2, blocked.Events.Count(e => e.Kind == BattleEventKind.MovementRejected));
    }

    [Fact]
    public void InterleavedBattlesKeepTheirOwnCommandFactoriesAndRejectNestedSteps()
    {
        var flow = new BattleFlow();
        var blocked = Connect(flow);
        var free = Connect(flow, 3);
        LocalBattle? nested = null;
        var bots = Bots(blocked, () => new Script((context, previous) =>
        {
            if (context.BattleId == blocked.BattleId)
            {
                Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => nested!.Advance(1)).Message);
                Assert.Throws<InvalidOperationException>(() => nested!.Dispose());
            }
            return previous.Tick == 0 ? [Order(context, previous, new StartMove())] : [];
        }), () => new LocalTestBot());
        var factory = LocalBattleSetup.CreateFactory(bots, (scope, battle) =>
        {
            if (battle.BattleId == blocked.BattleId)
                scope.Override(LocalBattleSetup.StartMove, () => _ => new Reject());
        });
        using var normal = Start(flow, free, factory);
        using (nested = Start(flow, blocked, factory))
        {
            var rejected = nested.Advance(1);
            Assert.Equal(OrderRejectionReason.CommandRejected, rejected.Events[0].Reason);
            Assert.Equal(150, rejected.Ships[0].X);
            Assert.Equal(155, normal.Advance(1).Ships[0].X);
        }
        Assert.Equal(160, normal.Advance(2).Ships[0].X);
    }
}
