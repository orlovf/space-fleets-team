using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class RuleFailureTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FullProfileSeparatesFailedTickFromFailedNotifications(bool failBeforeCommit)
    {
        var journey = new RuleJourney(new BattleSetupOptions(Height: 80, ShipsPerFleet: 1, Seed: 2));
        var battle = journey.Match(LocalBattleSetup.FuelMeteorsMissilesRefuel.Key);
        var id = battle.BattleId;
        var first = battle.Participants[0];
        var pilot = new Pilot();
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [first.Bot] = () => pilot,
            [battle.Participants[1].Bot] = () => new LocalTestBot()
        }));
        var observed = new List<BattleSnapshot>();
        var attempts = new List<BattleTermination>();
        var observerFailure = new ApplicationException("Observer unavailable.");
        var responseLost = new TimeoutException("Acknowledgement lost.");
        var host = new BattleHost(journey.Initializer, factory, message =>
        {
            attempts.Add(message);
            var status = journey.Service.Terminate(message);
            return !failBeforeCommit && attempts.Count == 1 ? throw responseLost : status;
        }, journey.Clock, snapshot =>
        {
            observed.Add(snapshot);
            if (snapshot.Tick == 100)
                throw observerFailure;
        });
        Assert.True(host.PrepareAndStart(id));
        for (var tick = 1; tick <= 99; tick++)
            host.Advance(id, tick);

        // 70 paid steps from X=150 bring the pilot to the tanker at X=500.
        var before = observed[98];
        Assert.Equal(500, before.Ships[0].X);
        Assert.Equal(30, before.Ships[0].Fuel);
        Assert.Equal(10, before.Ships[0].Missiles);
        Assert.Equal(300, before.Tanker!.Stock);
        Assert.Empty(before.Meteors);
        Assert.Empty(before.Rockets);
        Assert.Empty(attempts);
        if (failBeforeCommit)
        {
            // The result timestamp is read after transfers, shots, movement and collision resolution.
            var failure = new ApplicationException("No result timestamp.");
            journey.Clock.BeforeClockRead = () =>
            {
                journey.Clock.BeforeClockRead = null;
                throw failure;
            };
            Assert.Same(failure, Assert.Throws<ApplicationException>(() => host.Advance(id, 100)));
            var completion = Assert.IsType<BattleCompletion>(host.GetCompletion(id));
            Assert.Same(failure, completion.Failure);
            Assert.Null(completion.Result);
            Assert.Same(before, completion.Snapshot);
            Assert.Same(before, host.GetSnapshot(id));
            Assert.Null(host.GetReceipts(id, 100, first.PlayerId));
            Assert.Empty(host.GetReceipts(id, 99, first.PlayerId)!.Receipts);
            Assert.Equal(99, observed.Count);
            Assert.Null(host.GetObserverError(id));
            Assert.Equal(BattleEndReason.SimulationFailed, Assert.Single(attempts).Reason);
            Assert.Equal(OperationStatus.Applied, host.GetDelivery(id)!.Status);
            Assert.Throws<InvalidOperationException>(() => host.Advance(id, 100));
        }
        else
        {
            // Seed 2 puts the right meteor at X=850. At Y=70 it touches the enemy at Y=40.
            var last = host.Advance(id, 100);
            Assert.Equal(505, last.Ships[0].X);
            Assert.Equal(59, last.Ships[0].Fuel);
            Assert.Equal(9, last.Ships[0].Missiles);
            Assert.Equal(270, last.Tanker!.Stock);
            Assert.Equal(525, Assert.Single(last.Rockets).X);
            Assert.Equal(150, Assert.Single(last.Meteors).X);
            Assert.False(last.Ships[1].IsActive);
            Assert.Equal(1d, Assert.Single(last.Events, e => e.MeteorId?.Index == 1 &&
                e.Cause == DestructionCause.MeteorImpact).ContactFraction);
            Assert.Equal(first.FleetId, last.Result!.WinnerFleetId);
            Assert.Same(last, observed[99]);
            Assert.Same(observerFailure, host.GetObserverError(id));
            Assert.Same(responseLost, host.GetDelivery(id)!.Error);
            Assert.Equal(BattleEndReason.Victory, Assert.Single(attempts).Reason);
            Assert.All(battle.Participants, p => Assert.Null(journey.Service.GetParticipation(p.PlayerId)));
            Assert.Same(last, host.Advance(id, 100));
            Assert.Single(attempts);
            host.DeliverPending();
            host.DeliverPending();
            Assert.Equal(2, attempts.Count);
            Assert.Same(attempts[0], attempts[1]);
            Assert.Equal(OperationStatus.Duplicate, host.GetDelivery(id)!.Status);
            Assert.True(host.GetDelivery(id)!.IsConfirmed);
            Assert.Same(last, host.GetSnapshot(id));
            Assert.Same(last.Result, host.GetCompletion(id)!.Result);
            Assert.Equal(100, observed.Count);
        }
        Assert.Equal(100, pilot.Polls);
        Assert.Equal(1, pilot.Disposals);
        Assert.All(battle.Participants, p => Assert.Null(journey.Service.GetParticipation(p.PlayerId)));
    }

    private sealed class Pilot : IScenarioBot
    {
        private BotContext context = null!;
        internal int Polls { get; private set; }
        internal int Disposals { get; private set; }
        public void Bind(BotContext binding) => context = binding;
        public void Dispose() => Disposals++;

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            Polls++;
            var tick = previous.Tick + 1;
            ShipOrder Order(ShipAction action) => new(context.BattleId, context.PlayerId, context.FleetId,
                new ShipId(context.FleetId, 1), Guid.NewGuid(), tick, action);
            return tick switch
            {
                30 => [Order(new StartMove())],
                100 => [Order(new Refuel()), Order(new Fire())],
                _ => []
            };
        }
    }
}
