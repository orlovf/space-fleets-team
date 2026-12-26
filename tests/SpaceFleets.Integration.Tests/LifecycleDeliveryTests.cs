using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class LifecycleDeliveryTests
{
    [Fact]
    public void ExpiryClockFailureCannotBlockPendingRelease()
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle();
        var id = battle.BattleId;
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var calls = 0;
        var host = new BattleHost(flow.Initializer, flow.Factory, message =>
            ++calls == 1 ? throw new TimeoutException() : flow.Matchmaking.Terminate(message));
        Assert.False(host.PrepareAndStart(id));
        flow.AssertBusy(battle);
        var failure = new ApplicationException("Expiry clock failed.");
        flow.BeforeClockRead = () =>
        {
            flow.BeforeClockRead = null;
            throw failure;
        };
        Assert.Same(failure, Assert.Throws<ApplicationException>(host.DeliverPending));
        Assert.Equal(2, host.GetDelivery(id)!.Attempts);
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(id)!.Status);
        Assert.All(battle.Participants, player => Assert.Null(flow.Matchmaking.GetParticipation(player.PlayerId)));
        host.DeliverPending();
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void RetryAfterCleanupPreservesTheOutcomeAndNewApplications(bool bothFire, bool responseLost)
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(ShipsPerFleet: 1);
        var battle = flow.CreateBattle(limited: false);
        var id = battle.BattleId;
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var left = new Pilot(true);
        var right = new Pilot(bothFire);
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => left,
            [battle.Participants[1].Bot] = () => right
        }));
        var attempts = new List<BattleTermination>();
        var failure = new TimeoutException();
        OperationStatus Terminate(BattleTermination message)
        {
            attempts.Add(message);
            Assert.Equal(1, left.Disposals);
            Assert.Equal(1, right.Disposals);
            if (attempts.Count == 1 && !responseLost)
                throw failure;
            var status = flow.Matchmaking.Terminate(message);
            return attempts.Count == 1 ? throw failure : status;
        }

        var host = new BattleHost(flow.Initializer, factory, Terminate, flow);
        Assert.True(host.PrepareAndStart(id));
        for (var tick = 1; tick < 28; tick++)
            Assert.Null(host.Advance(id, tick).Result);
        Assert.Empty(attempts);
        flow.AssertBusy(battle);

        var last = host.Advance(id, 28);
        var result = Assert.IsType<BattleResult>(last.Result);
        Assert.Equal(28, result.FinalTick);
        Assert.Equal(bothFire ? BattleOutcome.Draw : BattleOutcome.Victory, result.Outcome);
        Assert.Equal(bothFire ? BattleResultReason.MutualDestruction : BattleResultReason.Elimination, result.Reason);
        var completion = Assert.IsType<BattleCompletion>(host.GetCompletion(id));
        Assert.Null(completion.Failure);
        Assert.Same(last, completion.Snapshot);
        Assert.Same(result, completion.Result);
        Assert.Equal(new BattleTermination(id, bothFire ? BattleEndReason.Draw : BattleEndReason.Victory),
            completion.Termination);
        Assert.Same(completion.Termination, Assert.Single(attempts));
        var pending = Assert.IsType<TerminationDelivery>(host.GetDelivery(id));
        Assert.Same(failure, pending.Error);
        Assert.False(pending.IsConfirmed);
        Assert.Equal(1, pending.Attempts);
        Assert.Same(last, host.Advance(id, 28));
        Assert.Single(attempts);

        // A failure before receipt still reserves both slots until the first successful sweep.
        if (!responseLost)
        {
            flow.AssertBusy(battle);
            host.DeliverPending();
        }
        Assert.All(battle.Participants, side => Assert.Null(flow.Matchmaking.GetParticipation(side.PlayerId)));
        var replacements = new[] { flow.NewRequest(1), flow.NewRequest(2) };
        Assert.All(replacements, next =>
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(next)));

        flow.Now += TimeSpan.FromMinutes(1);
        host.DeliverPending();
        host.DeliverPending();
        var confirmed = Assert.IsType<TerminationDelivery>(host.GetDelivery(id));
        Assert.True(confirmed.IsConfirmed);
        Assert.Equal(responseLost ? OperationStatus.Duplicate : OperationStatus.Applied, confirmed.Status);
        Assert.Equal(2, confirmed.Attempts);
        Assert.Null(confirmed.Error);
        Assert.Equal(2, attempts.Count);
        Assert.Same(attempts[0], attempts[1]);
        Assert.All(replacements, next => Assert.Equal(new PlayerParticipation(next.ApplicationId, null),
            flow.Matchmaking.GetParticipation(next.PlayerId)));
        Assert.Same(last, host.GetSnapshot(id));
        Assert.Same(result, host.GetCompletion(id)!.Result);
        Assert.Same(last, host.Advance(id, 28));
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 29));
        Assert.All(new[] { left, right }, pilot =>
        {
            Assert.Equal(28, pilot.Polls);
            Assert.Equal(1, pilot.Disposals);
            Assert.Equal(OrderRejection.Closed, pilot.AdmissionAtCleanup);
        });
    }

    private sealed class Pilot(bool fire) : IScenarioBot
    {
        private BotContext context = null!;
        internal int Polls { get; private set; }
        internal int Disposals { get; private set; }
        internal OrderRejection? AdmissionAtCleanup { get; private set; }

        public void Bind(BotContext binding) => context = binding;

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            Polls++;
            if (!fire || previous.Tick != 0)
                return [];
            return [new ShipOrder(context.BattleId, context.PlayerId, context.FleetId,
                new ShipId(context.FleetId, 1), Guid.NewGuid(), 1, new Fire())];
        }

        public void Dispose()
        {
            Disposals++;
            AdmissionAtCleanup = context.ProbeOrder(context.FleetId);
        }
    }
}
