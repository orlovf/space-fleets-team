using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class CancellationTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpiryReleasesBothPlayersAndOldTerminationCannotRemoveNewApplications(bool oneConnected)
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle();
        flow.Deliver(battle);
        if (oneConnected)
            Assert.Equal(ConnectionResult.Connected,
                flow.Initializer.Connect(battle.BattleId, battle.Participants[0].PlayerId));

        flow.Now = battle.ConnectDeadline.AddTicks(-1);
        flow.Initializer.Expire();
        Assert.Equal(BattlePhase.Waiting, flow.Initializer.GetPhase(battle.BattleId));
        flow.AssertBusy(battle);

        flow.Now = battle.ConnectDeadline;
        flow.Initializer.Expire();
        Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(battle.BattleId));
        AssertReleased(flow, battle);
        var applications = Resubmit(flow);
        Assert.Equal(OperationStatus.Duplicate, flow.Matchmaking.Terminate(Cancellation(battle)));
        flow.Initializer.Expire();
        AssertSearching(flow, applications);
    }

    [Fact]
    public void RepeatedDeliveryFailuresKeepSlotsUntilMatchmakingReceivesCancellation()
    {
        var attempts = new List<BattleTermination>();
        var flow = new BattleFlow(service => new Sink(message =>
        {
            attempts.Add(message);
            if (attempts.Count <= 3)
                throw new TimeoutException("Notification not delivered.");
            service.Submit(message);
        }));
        var battle = flow.CreateBattle();
        flow.Deliver(battle);
        flow.Now = battle.ConnectDeadline;
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            flow.Initializer.Expire();
            Assert.Equal(attempt, attempts.Count);
            Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(battle.BattleId));
            flow.AssertBusy(battle);
        }

        flow.Initializer.Expire();
        AssertReleased(flow, battle);
        flow.Initializer.Expire();
        Assert.Equal(4, attempts.Count);
        Assert.All(attempts, message => Assert.Equal(Cancellation(battle), message));
    }

    [Fact]
    public void LostResponseAfterCancellationRetriesAgainstNewApplicationsWithoutReleasingThem()
    {
        var attempts = new List<BattleTermination>();
        var flow = new BattleFlow(service => new Sink(message =>
        {
            attempts.Add(message);
            service.Submit(message);
            if (attempts.Count == 1)
                throw new TimeoutException("Response lost after cancellation.");
        }));
        var battle = flow.CreateBattle();
        flow.Deliver(battle);
        flow.Now = battle.ConnectDeadline;
        flow.Initializer.Expire();
        AssertReleased(flow, battle);
        var applications = Resubmit(flow);
        flow.Initializer.Expire();
        flow.Initializer.Expire();
        Assert.Equal(new[] { Cancellation(battle), Cancellation(battle) }, attempts);
        AssertSearching(flow, applications);
    }

    [Fact]
    public async Task InterruptedFailureWithBusyRegistryPreservesBothCancellations()
    {
        var timeout = TimeSpan.FromSeconds(10);
        using var locked = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var sending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var attempts = new List<BattleTermination>();
        var interrupted = false;
        var flow = new BattleFlow(service => new Sink(message =>
        {
            attempts.Add(message);
            if (sending.TrySetResult())
            {
                if (!locked.Wait(timeout))
                    throw new TimeoutException("Accept did not reach the clock.");
                interrupted = true;
                Thread.CurrentThread.Interrupt();
                throw new InvalidOperationException("Failed before delivery.");
            }
            service.Submit(message);
        }));
        var first = flow.CreateBattle();
        var second = flow.CreateBattle(3);
        flow.Deliver(first);
        flow.Deliver(second);
        flow.Now = first.ConnectDeadline;
        var later = flow.CreateBattle(5);

        // Keep the pending interrupt off the thread pool.
        Exception? error = null;
        var sweep = new Thread(() => error = Record.Exception(flow.Initializer.Expire)) { IsBackground = true };
        sweep.Start();
        await sending.Task.WaitAsync(timeout);
        flow.BeforeClockRead = () =>
        {
            flow.BeforeClockRead = null;
            locked.Set();
            if (!release.Wait(timeout + timeout))
                throw new TimeoutException("Registry not released.");
        };
        var registration = Task.Run(() => flow.Deliver(later));
        try
        {
            Assert.True(sweep.Join(timeout));
        }
        finally
        {
            release.Set();
            await registration.WaitAsync(timeout);
        }

        Assert.True(interrupted);
        for (var i = 0; i < 3; i++)
            flow.Initializer.Expire();
        Assert.All(new[] { first, second }, battle =>
        {
            Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(battle.BattleId));
            AssertReleased(flow, battle);
            Assert.Contains(Cancellation(battle), attempts);
        });
        Assert.Null(error);
        Assert.Equal(2, attempts.FindAll(message => message == attempts[0]).Count);
        var applications = new[] { flow.NewRequest(1), flow.NewRequest(2), flow.NewRequest(3), flow.NewRequest(4) };
        Assert.All(applications, request =>
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(request)));
        foreach (var battle in new[] { first, second })
            Assert.Equal(OperationStatus.Duplicate, flow.Matchmaking.Terminate(Cancellation(battle)));
        AssertSearching(flow, applications);
    }

    [Fact]
    public async Task SlowFirstNotificationDelaysNextDeliveryButDoesNotBlockAnotherBattle()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var attempts = new ConcurrentQueue<BattleTermination>();
        var flow = new BattleFlow(service => new Sink(message =>
        {
            attempts.Enqueue(message);
            if (entered.TrySetResult() && !release.Wait(timeout + timeout))
                throw new TimeoutException("Notification not released.");
            service.Submit(message);
        }));
        var first = flow.CreateBattle();
        flow.Deliver(first);
        var second = flow.CreateBattle(3);
        flow.Deliver(second);
        Assert.Equal(first.ConnectDeadline, second.ConnectDeadline);
        flow.Now = first.ConnectDeadline.AddTicks(-1);
        var later = flow.CreateBattle(5);
        flow.Deliver(later);
        flow.Now = first.ConnectDeadline;

        var sweep = Task.Run(flow.Initializer.Expire);
        try
        {
            await entered.Task.WaitAsync(timeout);
            await Task.Run(() =>
            {
                foreach (var battle in new[] { first, second })
                {
                    Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(battle.BattleId));
                    flow.AssertBusy(battle);
                }
                flow.Initializer.Expire();
                Assert.Single(attempts);
                flow.ConnectBoth(later);
            }).WaitAsync(timeout);
        }
        finally
        {
            release.Set();
            await sweep.WaitAsync(timeout);
        }

        Assert.Equal(2, attempts.Count);
        Assert.Contains(Cancellation(first), attempts);
        Assert.Contains(Cancellation(second), attempts);
        AssertReleased(flow, first);
        AssertReleased(flow, second);
        flow.AssertBusy(later);
    }

    private static BattleTermination Cancellation(BattleCreated battle) =>
        new(battle.BattleId, BattleEndReason.ConnectionCancelled);

    private static void AssertReleased(BattleFlow flow, BattleCreated battle) =>
        Assert.All(battle.Participants, player => Assert.Null(flow.Matchmaking.GetParticipation(player.PlayerId)));

    private static ApplicationRequest[] Resubmit(BattleFlow flow)
    {
        var applications = new[] { flow.NewRequest(1), flow.NewRequest(2) };
        Assert.All(applications, request =>
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(request)));
        return applications;
    }

    private static void AssertSearching(BattleFlow flow, ApplicationRequest[] applications) =>
        Assert.All(applications, request =>
            Assert.Equal(new PlayerParticipation(request.ApplicationId, null), flow.Matchmaking.GetParticipation(request.PlayerId)));
}
