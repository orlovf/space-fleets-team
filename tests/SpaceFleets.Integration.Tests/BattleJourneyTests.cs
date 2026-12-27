using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class BattleJourneyTests
{
    [Fact]
    public void VictoryReleasesBothApplicantsAndReplaysFromRecordedPacketsWithoutBots()
    {
        var flow = new BattleFlow();
        var options = new BattleSetupOptions(ShipsPerFleet: 1, Seed: 42);
        flow.Initializer.SetupOptions = options;
        var battle = flow.CreateBattle(limited: false);
        var id = battle.BattleId;
        flow.Deliver(battle);
        flow.ConnectBoth(battle);
        var packets = new List<Packet>();
        var snapshots = new List<BattleSnapshot>();
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => new Pilot(packets, true),
            [battle.Participants[1].Bot] = () => new Pilot(packets, false)
        }));
        var host = new BattleHost(flow.Initializer, factory, flow.Matchmaking.Terminate, flow, snapshots.Add);
        Assert.True(host.PrepareAndStart(id));
        snapshots.Add(Assert.IsType<BattleSnapshot>(host.GetSnapshot(id)));
        for (var tick = 1; tick < 28; tick++)
        {
            Assert.Null(host.Advance(id, tick).Result);
            Assert.Null(host.GetCompletion(id));
        }
        flow.AssertBusy(battle);
        var final = host.Advance(id, 28);
        Assert.Contains(snapshots[1].Events, e => e.Kind == BattleEventKind.ShipFired);
        Assert.Contains(snapshots[1].Events, e => e.Kind == BattleEventKind.ShipTurned);
        Assert.Contains(snapshots[2].Events, e => e.Kind == BattleEventKind.MovementStarted);
        Assert.Contains(snapshots[3].Events, e => e.Kind == BattleEventKind.OrderRejected);
        Assert.Contains(final.Events, e => e.Kind == BattleEventKind.ObjectsDestroyed);
        Assert.Contains(final.Events, e => e.Kind == BattleEventKind.WinnerDetermined);
        Assert.Contains(final.Events, e => e.Kind == BattleEventKind.BattleEnded);
        var expected = new BattleResult(id, battle.Participants, battle.SelectedProfile.Key, 28,
            BattleResultReason.Elimination, battle.Participants[0].FleetId, flow.Now);
        Assert.Equal(expected, final.Result);
        Assert.Equal(new BattleCompletion(new BattleTermination(id, BattleEndReason.Victory), final),
            host.GetCompletion(id));
        Assert.Same(final, host.Advance(id, 28));
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 29));
        host.DeliverPending();
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(id)!.Status);
        Assert.Equal(1, host.GetDelivery(id)!.Attempts);
        Assert.Null(host.GetObserverError(id));
        Assert.Equal(29, snapshots.Count);
        AssertReleased(flow, battle);

        var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options));
        Replay(ready, [.. packets], [.. snapshots], expected);
    }

    private static void Replay(BattleReady ready, ImmutableArray<Packet> packets,
        ImmutableArray<BattleSnapshot> snapshots, BattleResult expected)
    {
        var results = new List<BattleResult>();
        var replay = BattleState.ForReplay(ready, timeProvider: new BattleFlow { Now = expected.CompletedAt },
            onCompleted: results.Add);
        Assert.Equal(snapshots[0], replay.InitialSnapshot);
        Assert.Equal(expected.FinalTick * 2, packets.Length);
        var index = 0;
        for (var tick = 1; tick <= expected.FinalTick; tick++)
        {
            replay.Orders.OpenTick(tick);
            foreach (var participant in ready.Battle.Participants)
            {
                var packet = packets[index++];
                Assert.Equal(tick, packet.Tick);
                Assert.Equal(participant.PlayerId, packet.Sender);
                replay.Orders.Bind(packet.Sender).SubmitBatch(packet.Orders);
            }
            Assert.Equal(snapshots[tick], replay.Advance(tick));
        }
        Assert.Equal(expected, Assert.Single(results));
        Assert.Equal(snapshots[^1].Result, replay.Result);
    }

    [Fact]
    public void MissingSecondConnectionCancelsWithoutStartingSimulation()
    {
        var cancellations = new List<BattleTermination>();
        var flow = new BattleFlow(service => new Sink(message =>
        {
            cancellations.Add(message);
            service.Submit(message);
        }));
        var battle = flow.CreateBattle(limited: false);
        var id = battle.BattleId;
        flow.Deliver(battle);
        var host = new BattleHost(flow.Initializer, flow.Factory, flow.Matchmaking.Terminate, flow);
        Assert.Equal(ConnectionResult.Connected, flow.Initializer.Connect(id, battle.Participants[0].PlayerId));
        flow.Now = battle.ConnectDeadline.AddTicks(-1);
        host.DeliverPending();
        flow.AssertBusy(battle);
        flow.Now = battle.ConnectDeadline;
        host.DeliverPending();
        host.DeliverPending();
        Assert.Equal(new BattleTermination(id, BattleEndReason.ConnectionCancelled), Assert.Single(cancellations));
        Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(id));
        Assert.Throws<InvalidOperationException>(() => host.PrepareAndStart(id));
        Assert.Throws<InvalidOperationException>(() => host.Advance(id, 1));
        Assert.Empty(flow.Bots);
        Assert.Null(host.GetSnapshot(id));
        Assert.Null(host.GetCompletion(id));
        Assert.Null(host.GetDelivery(id));
        AssertReleased(flow, battle);
    }

    private static void AssertReleased(BattleFlow flow, BattleCreated battle)
    {
        Assert.All(battle.Participants, p => Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId)));
        foreach (var player in new[] { 1, 2 })
            Assert.Equal(OperationStatus.Applied, flow.Matchmaking.SubmitApplication(flow.NewRequest(player)));
    }

    private sealed record Packet(int Tick, PlayerId Sender, ImmutableArray<ShipOrder> Orders);

    private sealed class Pilot(List<Packet> journal, bool attacker) : IScenarioBot
    {
        private BotContext context = null!;
        public void Bind(BotContext binding) => context = binding;

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            ShipAction? action = (attacker, tick) switch
            {
                (true, 1) => new Fire(),
                (true, 2) => new StartMove(),
                (false, 1) => new Turn(90),
                (false, 3) => new Turn(0),
                _ => null
            };
            ImmutableArray<ShipOrder> orders = action is null ? [] :
                [new ShipOrder(context.BattleId, context.PlayerId, context.FleetId,
                    new ShipId(context.FleetId, 1), Guid.NewGuid(), tick, action)];
            journal.Add(new Packet(tick, context.PlayerId, orders));
            return orders;
        }

        public void Dispose() { }
    }
}
