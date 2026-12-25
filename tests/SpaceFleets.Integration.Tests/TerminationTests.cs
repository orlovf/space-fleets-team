using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class TerminationTests
{
    [Theory]
    [InlineData(BattleEndReason.InitializationFailed)]
    [InlineData(BattleEndReason.SimulationFailed)]
    public void ConfirmedTechnicalFailureReleasesBothPlayersOnlyOnce(BattleEndReason reason)
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle(limited: false);
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var accept = reason == BattleEndReason.SimulationFailed;
        var receiver = new Receiver(accept);
        var started = flow.Initializer.PrepareAndStart(battle.BattleId, flow.Factory, receiver);
        var termination = new BattleTermination(battle.BattleId, reason);
        var outbox = new TerminationOutbox(flow.Matchmaking);
        using (receiver.Session)
        {
            Assert.Equal(accept, started);
            Assert.Equal(accept ? BattlePhase.HandedOff : BattlePhase.PreparationFailed,
                flow.Initializer.GetPhase(battle.BattleId));
            // Report the failure explicitly at the corresponding lifecycle boundary.
            outbox.Record(termination);
        }
        Assert.All(flow.Bots, pair => Assert.Null(pair.Bot.Context));
        flow.AssertBusy(battle);

        outbox.DeliverPending();
        AssertConfirmed(outbox, termination, OperationStatus.Applied, 1);
        var applications = Resubmit(flow, battle);
        outbox.Record(termination);
        outbox.DeliverPending();
        AssertConfirmed(outbox, termination, OperationStatus.Applied, 1);
        AssertSearching(flow, applications);
    }

    [Theory]
    [InlineData(BattleEndReason.InitializationFailed)]
    [InlineData(BattleEndReason.SimulationFailed)]
    public void LostResponseRetriesOriginalTerminationWithoutRemovingNewSlots(BattleEndReason reason)
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle(limited: false);
        var termination = new BattleTermination(battle.BattleId, reason);
        var attempts = new List<BattleTermination>();
        var lost = new TimeoutException("Response lost after releasing both players.");
        var outbox = new TerminationOutbox(message =>
        {
            attempts.Add(message);
            var status = flow.Matchmaking.Terminate(message);
            return attempts.Count == 1 ? throw lost : status;
        });
        outbox.Record(termination);
        outbox.DeliverPending();
        var pending = Assert.IsType<TerminationDelivery>(outbox.Get(battle.BattleId));
        Assert.False(pending.IsConfirmed);
        Assert.Same(lost, pending.Error);
        Assert.Equal(1, pending.Attempts);
        var applications = Resubmit(flow, battle);

        outbox.DeliverPending();
        outbox.DeliverPending();
        Assert.Equal(new[] { termination, termination }, attempts);
        AssertConfirmed(outbox, termination, OperationStatus.Duplicate, 2);
        AssertSearching(flow, applications);
    }

    [Fact]
    public void FailureBeforeApplicationLeavesOnlyTheFailedBattlePending()
    {
        var flow = new BattleFlow();
        var first = flow.CreateBattle(limited: false);
        var second = flow.CreateBattle(3, limited: false);
        var initialization = new BattleTermination(first.BattleId, BattleEndReason.InitializationFailed);
        var simulation = new BattleTermination(second.BattleId, BattleEndReason.SimulationFailed);
        var attempts = new List<BattleTermination>();
        var failure = new TimeoutException("Failed before delivery.");
        var outbox = new TerminationOutbox(message =>
        {
            attempts.Add(message);
            return attempts.Count == 1 ? throw failure : flow.Matchmaking.Terminate(message);
        });
        outbox.Record(initialization);
        outbox.Record(simulation);
        outbox.DeliverPending();

        Assert.Equal(2, attempts.Count);
        Assert.Contains(initialization, attempts);
        Assert.Contains(simulation, attempts);
        var failed = attempts[0] == initialization ? first : second;
        var delivered = failed == first ? second : first;
        flow.AssertBusy(failed);
        var pending = Assert.IsType<TerminationDelivery>(outbox.Get(failed.BattleId));
        Assert.False(pending.IsConfirmed);
        Assert.Same(failure, pending.Error);
        AssertConfirmed(outbox, attempts[1], OperationStatus.Applied, 1);
        AssertReleased(flow, delivered);

        outbox.DeliverPending();
        Assert.Equal(3, attempts.Count);
        Assert.Equal(attempts[0], attempts[2]);
        AssertConfirmed(outbox, attempts[0], OperationStatus.Applied, 2);
        AssertReleased(flow, failed);
        AssertReleased(flow, delivered);
    }

    [Fact]
    public async Task InterruptedTerminationDoesNotBlockTheNextBattleOrRetry()
    {
        var flow = new BattleFlow();
        var first = flow.CreateBattle(limited: false);
        var second = flow.CreateBattle(3, limited: false);
        var matchmaking = flow.Matchmaking;
        var outbox = new TerminationOutbox(matchmaking);
        var initialization = new BattleTermination(first.BattleId, BattleEndReason.InitializationFailed);
        var simulation = new BattleTermination(second.BattleId, BattleEndReason.SimulationFailed);
        outbox.Record(initialization);
        outbox.Record(simulation);

        // Hold an unrelated transition inside Matchmaking while Terminate waits for its turn.
        Assert.Equal(OperationStatus.Applied, matchmaking.SubmitApplication(flow.NewRequest(5)));
        Assert.Equal(OperationStatus.Applied, matchmaking.SubmitApplication(flow.NewRequest(6)));
        var timeout = TimeSpan.FromSeconds(10);
        using var release = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var blocker = Task.Run(() => matchmaking.TryMatch(new BlockingHistory(entered, release)));
        var worker = new Thread(outbox.DeliverPending) { IsBackground = true };
        try
        {
            await entered.Task.WaitAsync(timeout);
            worker.Start();
            Assert.True(SpinWait.SpinUntil(() => worker.ThreadState.HasFlag(ThreadState.WaitSleepJoin), timeout));
            worker.Interrupt();
            Assert.True(SpinWait.SpinUntil(() =>
                outbox.Get(first.BattleId)?.Error is ThreadInterruptedException ||
                outbox.Get(second.BattleId)?.Error is ThreadInterruptedException, timeout));
        }
        finally
        {
            release.Set();
            await blocker.WaitAsync(timeout);
        }

        if (!worker.Join(timeout))
        {
            worker.Interrupt();
            worker.Join(timeout);
            Assert.Fail("Second termination blocked after interrupted wait.");
        }
        var failed = outbox.Get(first.BattleId)!.Error is null ? second : first;
        var delivered = failed == first ? second : first;
        var pending = failed == first ? initialization : simulation;
        Assert.IsType<ThreadInterruptedException>(outbox.Get(failed.BattleId)!.Error);
        AssertConfirmed(outbox, delivered == first ? initialization : simulation, OperationStatus.Applied, 1);
        AssertReleased(flow, delivered);
        flow.AssertBusy(failed);

        outbox.DeliverPending();
        AssertConfirmed(outbox, pending, OperationStatus.Applied, 2);
        AssertReleased(flow, first);
        AssertReleased(flow, second);
        for (var player = 1; player <= 4; player++)
            Assert.Equal(OperationStatus.Applied, matchmaking.SubmitApplication(flow.NewRequest(player)));
    }

    private sealed class BlockingHistory(TaskCompletionSource entered, ManualResetEventSlim release) : IMatchHistory
    {
        public int CountCompletedBattles(PlayerId first, PlayerId second)
        {
            entered.TrySetResult();
            if (!release.Wait(TimeSpan.FromSeconds(30)))
                throw new TimeoutException();
            return 0;
        }
    }

    [Fact]
    public void ConflictAndUnknownBattleRemainVisibleWithoutAffectingNewApplications()
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle(limited: false);
        var original = new BattleTermination(battle.BattleId, BattleEndReason.Victory);
        Assert.Equal(OperationStatus.Applied, flow.Matchmaking.Terminate(original));
        var applications = Resubmit(flow, battle);
        var outbox = new TerminationOutbox(flow.Matchmaking);
        var missing = new BattleId(new Guid(42, 0, 0, new byte[8]));
        outbox.Record(new BattleTermination(battle.BattleId, BattleEndReason.SimulationFailed));
        outbox.Record(new BattleTermination(missing, BattleEndReason.InitializationFailed));
        outbox.DeliverPending();

        var conflict = Assert.IsType<TerminationDelivery>(outbox.Get(battle.BattleId));
        Assert.False(conflict.IsConfirmed);
        Assert.Equal(OperationStatus.Conflict, conflict.Status);
        var unknown = Assert.IsType<TerminationDelivery>(outbox.Get(missing));
        Assert.False(unknown.IsConfirmed);
        Assert.Equal(OperationStatus.NotFound, unknown.Status);
        Assert.Equal(OperationStatus.Duplicate, flow.Matchmaking.Terminate(original));
        AssertSearching(flow, applications);
    }

    private sealed class Receiver(bool accept) : IBattleStarter
    {
        internal BattleSession? Session { get; private set; }

        public bool Start(BattleSession session)
        {
            if (accept)
                Session = session;
            return accept;
        }
    }

    private static void AssertConfirmed(TerminationOutbox outbox, BattleTermination termination,
        OperationStatus status, int attempts)
    {
        var delivery = Assert.IsType<TerminationDelivery>(outbox.Get(termination.BattleId));
        Assert.Equal(termination, delivery.Termination);
        Assert.True(delivery.IsConfirmed);
        Assert.Equal(status, delivery.Status);
        Assert.Equal(attempts, delivery.Attempts);
        Assert.Null(delivery.Error);
    }

    private static void AssertReleased(BattleFlow flow, BattleCreated battle) =>
        Assert.All(battle.Participants, player => Assert.Null(flow.Matchmaking.GetParticipation(player.PlayerId)));

    private static ApplicationRequest[] Resubmit(BattleFlow flow, BattleCreated battle)
    {
        AssertReleased(flow, battle);
        var applications = new[] { flow.NewRequest(1), flow.NewRequest(2) };
        Assert.All(applications, request =>
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(request)));
        return applications;
    }

    private static void AssertSearching(BattleFlow flow, ApplicationRequest[] applications) =>
        Assert.All(applications, request =>
            Assert.Equal(new PlayerParticipation(request.ApplicationId, null), flow.Matchmaking.GetParticipation(request.PlayerId)));
}
