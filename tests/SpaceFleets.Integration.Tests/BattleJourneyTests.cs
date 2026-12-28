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
        var expected = new BattleResult(id, battle.Participants, new RuleProfileKey("basic", 2), 28,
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

        for (var tick = 0; tick <= 28; tick++)
            RuleJourney.AssertFrame(ExpectedFrame(expected, packets, tick), snapshots[tick]);

        var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options));
        Replay(ready, [.. packets], [.. snapshots], expected);
    }

    private static BattleSnapshot ExpectedFrame(BattleResult result, List<Packet> packets, int tick)
    {
        Guid OrderId(int step, int side) => Assert.Single(packets[2 * (step - 1) + side].Orders).OrderId;
        var left = result.Participants[0];
        var right = result.Participants[1];
        var shooter = new ShipSnapshot(new ShipId(left.FleetId, 1), left.PlayerId,
            150 + 5 * Math.Max(tick - 1, 0), 300, 0, tick < 2 ? 0 : 50, 20, true, null);
        var target = new ShipSnapshot(new ShipId(right.FleetId, 1), right.PlayerId,
            850, 300, tick == 0 ? 180 : 270, 0, 20, tick < 28, null);
        var frame = new BattleSnapshot(result.BattleId, tick, [shooter, target]);
        if (tick == 0)
            return frame;

        var events = new List<BattleEvent>();
        if (tick == 1)
        {
            events.Add(new(BattleEventKind.ShipTurned, target.Id, right.PlayerId, OrderId(1, 1)));
            events.Add(new(BattleEventKind.ShipFired, shooter.Id, left.PlayerId, OrderId(1, 0)));
        }
        if (tick == 2)
            events.Add(new(BattleEventKind.MovementStarted, shooter.Id, left.PlayerId, OrderId(2, 0)));
        if (tick == 3)
            events.Add(new(BattleEventKind.OrderRejected, target.Id, right.PlayerId, OrderId(3, 1),
                OrderRejectionReason.InvalidTurn));

        var final = tick == 28;
        var path = RuleMatrixExpected.WinningShot(result.BattleId, shooter, OrderId(1, 0),
            150 + 25 * (tick - 1), final);
        frame = frame with { RocketPaths = [path], Rockets = final ? [] : [path.End], Result = final ? result : null };
        RuleMatrixExpected.FinishEvents(events, target.Id, frame.Result, frame);
        return frame with { Events = [.. events] };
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
