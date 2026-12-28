using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class FullRuleJourneyTests
{
    private static Guid OrderId(int tick) => new(tick, 0, 0, new byte[8]);

    private sealed class Pilot(bool moving, List<RulePacket> packets) : IScenarioBot
    {
        private BotContext context = null!;
        public void Bind(BotContext binding) => context = binding;

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            ShipAction? action = (moving, tick) switch
            {
                (true, 1) => new StartMove(),
                (false, 1) => new Turn(0),
                (true, 51) => new Refuel(),
                (true, 125) => new Fire(),
                _ => null
            };
            ImmutableArray<ShipOrder> orders = action is null ? [] :
                [new ShipOrder(context.BattleId, context.PlayerId, context.FleetId,
                    new ShipId(context.FleetId, 1), OrderId(tick), tick, action)];
            packets.Add(new RulePacket(tick, context.PlayerId, orders));
            return orders;
        }

        public void Dispose() { }
    }

    [Fact]
    public void FullProfileMatchesCalculatedFramesAndReplaysEveryPacketWithoutBots()
    {
        var options = new BattleSetupOptions(Height: 595, ShipsPerFleet: 1, Seed: 2);
        var flow = new RuleJourney(options);
        var key = new RuleProfileKey("extended-fuel-meteors-missiles-refuel", 1);
        var battle = flow.Match(key);
        var id = battle.BattleId;
        var packets = new List<RulePacket>();
        var replies = new List<PlayerReceipts>();
        var frames = new List<BattleSnapshot>();
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = () => new Pilot(true, packets),
            [battle.Participants[1].Bot] = () => new Pilot(false, packets)
        }));
        var host = new BattleHost(flow.Initializer, factory, flow.Service.Terminate, flow.Clock, frames.Add);
        Assert.True(host.PrepareAndStart(id));
        var initial = Assert.IsType<BattleSnapshot>(host.GetSnapshot(id));
        frames.Add(initial);
        var ready = new BattleReady(battle, options.ToSettings(), initial.Ships) { Tanker = initial.Tanker };
        Assert.Equal(2, ready.Settings.Seed);
        Assert.Equal(new[] { "fuel", "meteors", "missiles", "refuel" }, battle.SelectedProfile.Rules.Select(r => r.RuleId));
        Assert.All(battle.SelectedProfile.Rules, r => Assert.Equal(1, r.Version));
        var end = DateTimeOffset.UnixEpoch.AddMilliseconds(12600);
        var result = new BattleResult(id, battle.Participants, key, 126, BattleResultReason.Elimination,
            battle.Participants[0].FleetId, end);
        for (var tick = 1; tick <= 126; tick++)
        {
            flow.Clock.Now = DateTimeOffset.UnixEpoch.AddMilliseconds(100 * tick);
            var frame = host.Advance(id, tick);
            Assert.Equal(frames[tick], frame);
            foreach (var side in battle.Participants)
            {
                var response = Assert.IsType<PlayerReceipts>(host.GetReceipts(id, tick, side.PlayerId));
                Assert.Equal(side.PlayerId, response.Sender);
                var packet = packets[replies.Count];
                Assert.Equal(side.PlayerId, packet.Sender);
                Assert.Equal(tick, packet.Tick);
                Assert.Equal(packet.Orders.Select(o => o.Action is Turn
                    ? new OrderReceipt(o, OrderStatus.Rejected, OrderRejectionReason.InvalidTurn)
                    : new OrderReceipt(o, OrderStatus.Accepted)), response.Receipts);
                replies.Add(response);
            }
        }

        Assert.Same(frames[^1], host.Advance(id, 126));
        Assert.Equal(127, frames.Count);
        Assert.Equal(252, packets.Count);
        Assert.Equal(1, host.GetDelivery(id)!.Attempts);
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(id)!.Status);
        Assert.Equal(result, host.GetCompletion(id)!.Result);
        Assert.All(battle.Participants, p => Assert.Null(flow.Service.GetParticipation(p.PlayerId)));
        foreach (var player in new[] { 1, 2 })
            Assert.Equal(OperationStatus.Applied, flow.Service.SubmitApplication(flow.Clock.NewRequest(player) with
            {
                AcceptedProfiles = [key]
            }));

        var recording = new RuleRecording(ready, typeof(BattleState).Module.ModuleVersionId, end,
            [.. packets], [.. replies], [.. frames]);
        for (var tick = 0; tick <= 126; tick++)
        {
            var expected = Expected(result, tick);
            var actual = recording.Frames[tick];
            RuleJourney.AssertFrame(expected, actual);
        }
        recording.AssertReplay();
        CheckComparison(recording);
    }

    // Closed-form expectations for this one lane, independent of world construction and the flight solver.
    private static BattleSnapshot Expected(BattleResult result, int tick)
    {
        var left = result.Participants[0];
        var right = result.Participants[1];
        var final = tick == 126;
        var mover = new ShipSnapshot(new ShipId(left.FleetId, 1), left.PlayerId, 150 + 5 * tick, 297.5,
            0, tick == 0 ? 0 : 50, 20, true, (tick < 51 ? 100 : 130) - tick)
        { Missiles = tick < 125 ? 10 : 9 };
        var target = new ShipSnapshot(new ShipId(right.FleetId, 1), right.PlayerId, 850, 297.5,
            180, 0, 20, !final, 100)
        { Missiles = 10 };
        var frame = new BattleSnapshot(result.BattleId, tick, [mover, target])
        {
            Tanker = new TankerSnapshot(500, 297.5, tick < 51 ? 300 : 270)
        };
        if (tick == 0)
            return frame;

        var events = new List<BattleEvent>();
        if (tick == 1)
        {
            events.Add(new(BattleEventKind.OrderRejected, target.Id, right.PlayerId, OrderId(1), OrderRejectionReason.InvalidTurn));
            events.Add(new(BattleEventKind.MovementStarted, mover.Id, left.PlayerId, OrderId(1)));
        }
        if (tick == 51)
            events.Add(new(BattleEventKind.ShipRefueled, mover.Id, left.PlayerId, OrderId(51)) { FuelTransferred = 30 });
        if (tick >= 125)
        {
            if (tick == 125)
                events.Add(new(BattleEventKind.ShipFired, mover.Id, left.PlayerId, OrderId(125)));
            var id = new RocketId(result.BattleId, left.PlayerId, OrderId(125));
            var start = new RocketSnapshot(id, mover.Id, tick == 125 ? 770 : 795, 297.5, 0, 250, 2);
            var end = start with { X = start.X + 25 };
            frame = frame with { Rockets = [end], RocketPaths = [new RocketPath(start, end, 1, false)] };
        }
        if (tick >= 100)
        {
            var y = 595 - 10 * (tick - 100);
            var a = new MeteorSnapshot(new MeteorId(result.BattleId, 1, 0), 150, y, 270, 100, 10);
            var b = new MeteorSnapshot(new MeteorId(result.BattleId, 1, 1), 850, y, 270, 100, 10);
            if (tick == 100)
            {
                events.Add(new(BattleEventKind.MeteorCreated) { MeteorId = a.Id });
                events.Add(new(BattleEventKind.MeteorCreated) { MeteorId = b.Id });
            }
            var first = new MeteorPath(a, a with { Y = y - 10 }, 1, false);
            // At tick 126 the right meteor starts at Y=335. First contact is at 297.5 + 20 + 10.
            var second = new MeteorPath(b, b with { Y = final ? 327.5 : y - 10 }, final ? 0.75 : 1, false);
            frame = frame with
            {
                Meteors = final ? [first.End] : [first.End, second.End],
                MeteorPaths = [first, second]
            };
        }
        events.Add(new(BattleEventKind.ObjectsMoved));
        if (final)
        {
            var impact = new BattleEvent(BattleEventKind.ObjectsDestroyed)
            {
                Cause = DestructionCause.MeteorImpact,
                ContactFraction = 0.75
            };
            events.Add(impact with { MeteorId = new MeteorId(result.BattleId, 1, 1) });
            events.Add(impact with { ShipId = target.Id });
            events.Add(new(BattleEventKind.WinnerDetermined)
            {
                WinnerFleetId = left.FleetId,
                ResultReason = BattleResultReason.Elimination
            });
            events.Add(new(BattleEventKind.BattleEnded));
        }
        else
            events.Add(new(BattleEventKind.BattleContinues));
        return frame with { Events = [.. events], Result = final ? result : null };
    }

    private static void CheckComparison(RuleRecording log)
    {
        var initial = log.Frames[0];
        var ship = initial.Ships[0];
        foreach (var x in new[] { Math.BitDecrement(ship.X), Math.BitIncrement(ship.X) })
        {
            var changed = initial with { Ships = initial.Ships.SetItem(0, ship with { X = x }) };
            Assert.ThrowsAny<Xunit.Sdk.XunitException>(() => RuleJourney.AssertFrame(initial, changed));
        }

        var last = log.Frames[^1];
        Assert.NotEqual(last, last with { Ships = last.Ships.SetItem(0, last.Ships[0] with { Fuel = 5 }) });
        Assert.NotEqual(last, last with { Ships = last.Ships.SetItem(0, last.Ships[0] with { Missiles = 10 }) });
        Assert.NotEqual(last, last with { Tanker = last.Tanker! with { Stock = 271 } });
        Assert.NotEqual(last, last with { Rockets = [] });
        Assert.NotEqual(last, last with { RocketPaths = [] });
        Assert.NotEqual(last, last with { Meteors = [] });
        Assert.NotEqual(last, last with { MeteorPaths = last.MeteorPaths.SetItem(1, last.MeteorPaths[1] with { EndFraction = 1 }) });
        Assert.NotEqual(last, last with { Events = last.Events.SetItem(1, last.Events[1] with { ContactFraction = 1 }) });
        Assert.NotEqual(last, last with { Events = [.. last.Events.Reverse()] });
        Assert.NotEqual(last, last with { Result = last.Result! with { CompletedAt = log.CompletedAt.AddTicks(1) } });
        var receipt = Assert.Single(log.Replies[0].Receipts);
        Assert.NotEqual(receipt, receipt with { Status = OrderStatus.Rejected });
        Assert.NotEqual(log.Ready, log.Ready with { Settings = log.Ready.Settings with { Seed = 3 } });
    }
}
