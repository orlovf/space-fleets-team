using System;
using System.Collections.Generic;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class LifecyclePreparationTests
{
    [Fact]
    public void ExpiryAndRetryStayWithInitializationWithoutCreatingATickOrSecondDelivery()
    {
        var attempts = new List<BattleTermination>();
        var flow = new BattleFlow(service => new Sink(message =>
        {
            attempts.Add(message);
            if (attempts.Count == 1)
                throw new TimeoutException();
            service.Submit(message);
        }));
        var battle = flow.CreateBattle(limited: false);
        var id = battle.BattleId;
        flow.Deliver(battle);
        var host = new BattleHost(flow.Initializer, flow.Factory, flow.Matchmaking.Terminate, flow);
        flow.Now = battle.ConnectDeadline.AddTicks(-1);
        host.DeliverPending();
        Assert.Equal(BattlePhase.Waiting, flow.Initializer.GetPhase(id));
        Assert.Empty(attempts);
        flow.AssertBusy(battle);

        flow.Now = battle.ConnectDeadline;
        host.DeliverPending();
        Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(id));
        Assert.Single(attempts);
        flow.AssertBusy(battle);
        host.DeliverPending();
        var cancelled = new BattleTermination(id, BattleEndReason.ConnectionCancelled);
        Assert.Equal(new[] { cancelled, cancelled }, attempts);
        Assert.Null(host.GetSnapshot(id));
        Assert.Null(host.GetCompletion(id));
        Assert.Null(host.GetDelivery(id));
        Assert.Empty(flow.Bots);
        AssertReleasedAndResubmit(flow, battle, host);
        Assert.Equal(2, attempts.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ConfirmedPreparationFailureReleasesBothPlayersWithoutAResult(bool refused)
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle(limited: refused);
        var id = battle.BattleId;
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        flow.AssertBusy(battle);
        // The F-03 factory accepts fuel during preparation but has no game command registrations.
        var host = new BattleHost(flow.Initializer, flow.Factory, flow.Matchmaking.Terminate, flow);
        if (refused)
            Assert.False(host.PrepareAndStart(id));
        else
            Assert.Throws<KeyNotFoundException>(() => host.PrepareAndStart(id));

        Assert.Equal(BattlePhase.PreparationFailed, flow.Initializer.GetPhase(id));
        Assert.Equal(2, flow.Bots.Count);
        Assert.All(flow.Bots, entry => Assert.Null(entry.Bot.Context));
        var completion = Assert.IsType<BattleCompletion>(host.GetCompletion(id));
        Assert.Equal(new BattleTermination(id, BattleEndReason.InitializationFailed), completion.Termination);
        Assert.Null(completion.LastTick);
        Assert.Null(completion.Snapshot);
        Assert.Null(completion.Result);
        Assert.Null(host.GetSnapshot(id));
        if (!refused)
            Assert.IsType<KeyNotFoundException>(completion.Failure);
        var delivery = Assert.IsType<TerminationDelivery>(host.GetDelivery(id));
        Assert.Equal(completion.Termination, delivery.Termination);
        Assert.Equal(OperationStatus.Applied, delivery.Status);
        Assert.Equal(1, delivery.Attempts);
        AssertReleasedAndResubmit(flow, battle, host);
        Assert.Equal(delivery, host.GetDelivery(id));
    }

    [Fact]
    public void PrematureAndRepeatedStartCannotReleaseAnActiveBattle()
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle(limited: false);
        var id = battle.BattleId;
        flow.Deliver(battle);
        var left = new LocalTestBot();
        var right = new LocalTestBot();
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => left,
            [battle.Participants[1].Bot] = () => right
        }));
        var host = new BattleHost(flow.Initializer, factory, flow.Matchmaking.Terminate, flow);
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 1));
        Assert.Throws<InvalidOperationException>(() => host.PrepareAndStart(id));
        Assert.Equal(BattlePhase.Waiting, flow.Initializer.GetPhase(id));
        Assert.Null(host.GetCompletion(id));
        flow.AssertBusy(battle);
        flow.ConnectBoth(battle);
        Assert.True(host.PrepareAndStart(id));
        var initial = Assert.IsType<BattleSnapshot>(host.GetSnapshot(id));
        Assert.Equal(0, initial.Tick);
        Assert.Throws<InvalidOperationException>(() => host.PrepareAndStart(id));
        Assert.Equal(BattlePhase.HandedOff, flow.Initializer.GetPhase(id));
        Assert.Same(initial, host.GetSnapshot(id));
        Assert.Null(host.GetCompletion(id));
        Assert.Null(host.GetDelivery(id));
        Assert.NotNull(left.Context);
        Assert.NotNull(right.Context);
        flow.AssertBusy(battle);
        for (var tick = 1; tick < 1200; tick++)
            host.Advance(id, tick);
        flow.AssertBusy(battle);
        var last = host.Advance(id, 1200);
        Assert.Equal(BattleResultReason.TickLimit, last.Result!.Reason);
        Assert.Same(last, host.GetSnapshot(id));
        Assert.Null(left.Context);
        Assert.Null(right.Context);
        Assert.Equal(BattlePhase.HandedOff, flow.Initializer.GetPhase(id));
        AssertReleasedAndResubmit(flow, battle, host);
    }

    private static void AssertReleasedAndResubmit(BattleFlow flow, BattleCreated battle, BattleHost host)
    {
        Assert.All(battle.Participants, player => Assert.Null(flow.Matchmaking.GetParticipation(player.PlayerId)));
        var requests = new[] { flow.NewRequest(1), flow.NewRequest(2) };
        Assert.All(requests, request =>
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(request)));
        host.DeliverPending();
        Assert.All(requests, request =>
            Assert.Equal(new PlayerParticipation(request.ApplicationId, null),
                flow.Matchmaking.GetParticipation(request.PlayerId)));
    }
}
