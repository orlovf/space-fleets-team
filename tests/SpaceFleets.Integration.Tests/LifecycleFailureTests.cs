using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class LifecycleFailureTests
{
    private sealed class Pilot : IScenarioBot
    {
        internal BotContext Context { get; private set; } = null!;
        internal Func<BattleSnapshot, ShipAction?> Decide { get; set; } = _ => null;
        internal Action? Cleanup { get; set; }
        internal int Polls { get; private set; }
        internal int Disposals { get; private set; }

        public void Bind(BotContext context) => Context = context;

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            Polls++;
            if (Decide(previous) is not { } action)
                return [];
            return [new ShipOrder(Context.BattleId, Context.PlayerId, Context.FleetId,
                new ShipId(Context.FleetId, 1), Guid.NewGuid(), previous.Tick + 1, action)];
        }

        public void Dispose()
        {
            Disposals++;
            Cleanup?.Invoke();
        }
    }

    private static BattleCreated Connect(BattleFlow flow, int player = 1)
    {
        flow.Initializer.SetupOptions = new BattleSetupOptions(Width: 345, ShipsPerFleet: 1);
        var battle = flow.CreateBattle(player, limited: false);
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        return battle;
    }

    private static BattleScopeFactory Factory(BattleCreated battle, Pilot first, Pilot second) =>
        LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => first,
            [battle.Participants[1].Bot] = () => second
        }));

    private static void Resubmit(BattleFlow flow, BattleCreated battle)
    {
        foreach (var side in battle.Participants)
            Assert.Null(flow.Matchmaking.GetParticipation(side.PlayerId));
        foreach (var player in new[] { 1, 2 })
        {
            var request = flow.NewRequest(player);
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(request));
            Assert.Equal(new PlayerParticipation(request.ApplicationId, null),
                flow.Matchmaking.GetParticipation(request.PlayerId));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void BotOrCommandFailureRetainsOnlyThePreviousCommittedTick(bool commandFails)
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        var id = battle.BattleId;
        var failure = new ApplicationException("Simulation stopped.");
        var cleanup = new ApplicationException("Cleanup failed.");
        var first = new Pilot { Decide = s => s.Tick == 0 ? new Turn(0) : new StartMove() };
        var second = new Pilot
        {
            Decide = s => s.Tick == 1 && !commandFails ? throw failure : null,
            Cleanup = () => throw cleanup
        };
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => first,
            [battle.Participants[1].Bot] = () => second
        }), (scope, _) =>
        {
            if (commandFails)
                scope.Override(LocalBattleSetup.StartMove, () => _ => throw failure);
        });
        var seen = new List<BattleSnapshot>();
        var host = new BattleHost(flow.Initializer, factory, flow.Matchmaking.Terminate, flow, seen.Add);
        Assert.True(host.PrepareAndStart(id));
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 0));
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 2));
        Assert.Equal(0, first.Polls);
        var before = host.Advance(id, 1);
        Assert.Equal(OrderRejectionReason.InvalidTurn, before.Events[0].Reason);
        var receipts = Assert.IsType<PlayerReceipts>(host.GetReceipts(id, 1, first.Context.PlayerId));
        Assert.Equal(OrderRejectionReason.InvalidTurn, Assert.Single(receipts.Receipts).Reason);
        Assert.Same(before, host.Advance(id, 1));
        Assert.Null(host.GetCompletion(id));
        flow.AssertBusy(battle);
        Assert.Same(failure, Assert.Throws<ApplicationException>(() => host.Advance(id, 2)));
        var completed = Assert.IsType<BattleCompletion>(host.GetCompletion(id));
        Assert.Equal(BattleEndReason.SimulationFailed, completed.Termination.Reason);
        Assert.Same(receipts, host.GetReceipts(id, 1, first.Context.PlayerId));
        Assert.Null(host.GetReceipts(id, 2, first.Context.PlayerId));
        Assert.Equal(1, completed.LastTick);
        Assert.Same(failure, completed.Failure);
        Assert.Same(cleanup, Assert.Single(completed.CleanupError!.InnerExceptions));
        Assert.Null(completed.Result);
        Assert.Same(before, completed.Snapshot);
        Assert.Same(before, host.GetSnapshot(id));
        Assert.Same(before, Assert.Single(seen));
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(id)!.Status);
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 2));
        Assert.Throws<InvalidOperationException>(() => host.PrepareAndStart(id));
        foreach (var pilot in new[] { first, second })
        {
            Assert.Equal(2, pilot.Polls);
            Assert.Equal(1, pilot.Disposals);
            Assert.Equal(OrderRejection.Closed, pilot.Context.ProbeOrder(pilot.Context.FleetId));
        }
        Resubmit(flow, battle);
    }

    [Fact]
    public void ResultAndPendingMessagePrecedeCleanupAndSurviveFailuresOfBothBotsAndObserver()
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        var id = battle.BattleId;
        var host = (BattleHost)null!;
        var first = new Pilot { Decide = _ => new Fire() };
        var second = new Pilot();
        var observerError = new ApplicationException("Observer failed.");
        var firstError = new ApplicationException("First cleanup failed.");
        var secondError = new ApplicationException("Second cleanup failed.");
        var order = new List<string>();
        BattleResult? saved = null;
        void CheckCleanup(Pilot pilot, Exception error)
        {
            order.Add("cleanup");
            Assert.Equal(OrderRejection.Closed, pilot.Context.ProbeOrder(pilot.Context.FleetId));
            var record = Assert.IsType<BattleCompletion>(host.GetCompletion(id));
            saved = Assert.IsType<BattleResult>(record.Result);
            Assert.Same(record.Snapshot, host.GetSnapshot(id));
            Assert.Equal(pilot.Context.PlayerId, host.GetReceipts(id, 1, pilot.Context.PlayerId)!.Sender);
            Assert.Same(record.Termination, host.GetDelivery(id)!.Termination);
            Assert.Equal(0, host.GetDelivery(id)!.Attempts);
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => host.Advance(id, 1)).Message);
            throw error;
        }
        first.Cleanup = () => CheckCleanup(first, firstError);
        second.Cleanup = () => CheckCleanup(second, secondError);
        host = new BattleHost(flow.Initializer, Factory(battle, first, second), message =>
        {
            order.Add("send");
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(host.DeliverPending).Message);
            return flow.Matchmaking.Terminate(message);
        }, flow, snapshot =>
        {
            order.Add("observe");
            Assert.Same(saved, snapshot.Result);
            Assert.Equal(OrderStatus.Accepted,
                Assert.Single(host.GetReceipts(id, snapshot.Tick, first.Context.PlayerId)!.Receipts).Status);
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => host.Advance(id, 2)).Message);
            throw observerError;
        });
        Assert.True(host.PrepareAndStart(id));
        var last = host.Advance(id, 1);
        Assert.Same(last, host.Advance(id, 1));
        host.DeliverPending();
        var completion = Assert.IsType<BattleCompletion>(host.GetCompletion(id));
        Assert.Equal(BattleEndReason.Victory, completion.Termination.Reason);
        Assert.Null(completion.Failure);
        Assert.Same(last.Result, saved);
        Assert.Same(saved, completion.Result);
        Assert.Same(observerError, host.GetObserverError(id));
        Assert.Contains(firstError, completion.CleanupError!.InnerExceptions);
        Assert.Contains(secondError, completion.CleanupError.InnerExceptions);
        Assert.Equal(new[] { "cleanup", "cleanup", "send", "observe" }, order);
        Assert.True(host.GetDelivery(id)!.IsConfirmed);
        Resubmit(flow, battle);
    }

    [Fact]
    public void FailedFirstStepDoesNotAffectTheOtherSessionOrLoseItsOwnPendingMessage()
    {
        var flow = new BattleFlow();
        var a = Connect(flow);
        var b = Connect(flow, 3);
        var pilots = new Queue<Pilot>([new Pilot { Decide = _ => throw new ApplicationException() },
            new Pilot(), new Pilot { Decide = _ => new Fire() }, new Pilot()]);
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [a.Participants[0].Bot] = pilots.Dequeue,
            [a.Participants[1].Bot] = pilots.Dequeue
        }));
        var unavailable = true;
        var host = new BattleHost(flow.Initializer, factory, message =>
            unavailable && message.BattleId == a.BattleId ? throw new TimeoutException() : flow.Matchmaking.Terminate(message));
        Assert.True(host.PrepareAndStart(a.BattleId));
        Assert.True(host.PrepareAndStart(b.BattleId));
        var initial = host.GetSnapshot(a.BattleId);
        Assert.Throws<ApplicationException>(() => host.Advance(a.BattleId, 1));
        Assert.Equal(0, host.GetCompletion(a.BattleId)!.LastTick);
        Assert.Same(initial, host.GetSnapshot(a.BattleId));
        Assert.Null(initial!.Result);
        Assert.Equal(BattleOutcome.Victory, host.Advance(b.BattleId, 1).Result!.Outcome);
        Assert.All(b.Participants, p => Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId)));
        flow.AssertBusy(a);
        Assert.False(host.GetDelivery(a.BattleId)!.IsConfirmed);
        unavailable = false;
        host.DeliverPending();
        Assert.True(host.GetDelivery(a.BattleId)!.IsConfirmed);
        Resubmit(flow, a);
    }

    [Fact]
    public void AnAlreadyClaimedScopeIsNotAConfirmedPreparationFailure()
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        using var scope = flow.Initializer.CreateScope(battle.BattleId, flow.Factory);
        var host = new BattleHost(flow.Initializer, flow.Factory, flow.Matchmaking.Terminate);
        Assert.Throws<InvalidOperationException>(() => host.PrepareAndStart(battle.BattleId));
        Assert.Equal(BattlePhase.Preparing, flow.Initializer.GetPhase(battle.BattleId));
        Assert.Null(host.GetCompletion(battle.BattleId));
        Assert.Null(host.GetDelivery(battle.BattleId));
        flow.AssertBusy(battle);
    }

    [Fact]
    public void GetOrdersCannotReenterTheHostBeforeTheStepCommits()
    {
        var flow = new BattleFlow();
        var battle = Connect(flow);
        var id = battle.BattleId;
        var first = new Pilot();
        var second = new Pilot();
        var seen = new List<BattleSnapshot>();
        var host = new BattleHost(flow.Initializer, Factory(battle, first, second),
            flow.Matchmaking.Terminate, flow, seen.Add);
        Assert.True(host.PrepareAndStart(id));
        var previous = host.Advance(id, 1);
        second.Decide = snapshot =>
        {
            Assert.Same(previous, snapshot);
            // Even a replay must pass the host guard before returning the cached snapshot.
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => host.Advance(id, 1)).Message);
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => host.Advance(id, 2)).Message);
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(() => host.PrepareAndStart(id)).Message);
            Assert.Equal("Busy", Assert.Throws<InvalidOperationException>(host.DeliverPending).Message);
            Assert.Same(previous, host.GetSnapshot(id));
            Assert.Same(previous, Assert.Single(seen));
            return null;
        };

        var current = host.Advance(id, 2);
        Assert.Equal(2, current.Tick);
        Assert.Same(current, host.Advance(id, 2));
        Assert.Equal(2, seen.Count);
        Assert.Same(current, seen[1]);
        Assert.Equal(2, first.Polls);
        Assert.Equal(2, second.Polls);
        Assert.Null(host.GetCompletion(id));
        Assert.Null(host.GetDelivery(id));
        flow.AssertBusy(battle);

        second.Decide = _ => new Fire();
        Assert.Equal(BattleOutcome.Victory, host.Advance(id, 3).Result!.Outcome);
        Assert.Equal(1, first.Disposals);
        Assert.Equal(1, second.Disposals);
        Resubmit(flow, battle);
    }
}
