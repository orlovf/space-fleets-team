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

public sealed class RuleMatrixTests
{
    private static readonly BattleSetupOptions Options = new(ShipsPerFleet: 1, Seed: 2);

    [Theory]
    [InlineData("basic", false, false, false, false)]
    [InlineData("extended-fuel", true, false, false, false)]
    [InlineData("extended-missiles", false, true, false, false)]
    [InlineData("extended-meteors", false, false, true, false)]
    [InlineData("extended-fuel-missiles", true, true, false, false)]
    [InlineData("extended-fuel-meteors", true, false, true, false)]
    [InlineData("extended-meteors-missiles", false, true, true, false)]
    [InlineData("extended-fuel-meteors-missiles", true, true, true, false)]
    [InlineData("extended-fuel-refuel", true, false, false, true)]
    [InlineData("extended-fuel-missiles-refuel", true, true, false, true)]
    [InlineData("extended-fuel-meteors-refuel", true, false, true, true)]
    [InlineData("extended-fuel-meteors-missiles-refuel", true, true, true, true)]
    public void AgreedRulesDetermineResourcesAndTheWinningHit(string name, bool fuel, bool missiles,
        bool meteors, bool refuel)
    {
        var journey = new RuleJourney(Options);
        var key = new RuleProfileKey(name, name == "basic" ? 2 : 1);
        var battle = journey.Match(key);
        Assert.Equal(key, battle.SelectedProfile.Key);
        var first = battle.Participants[0];
        var second = battle.Participants[1];
        var id = battle.BattleId;
        var packets = new List<RulePacket>();
        var replies = new List<PlayerReceipts>();
        var frames = new List<BattleSnapshot>();
        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [first.Bot] = () => new Pilot(true, packets),
            [second.Bot] = () => new Pilot(false, packets)
        }));
        var host = new BattleHost(journey.Initializer, factory, journey.Service.Terminate, journey.Clock, frames.Add);
        Assert.True(host.PrepareAndStart(id));
        var initial = Assert.IsType<BattleSnapshot>(host.GetSnapshot(id));
        frames.Add(initial);
        var ready = new BattleReady(battle, Options.ToSettings(), initial.Ships) { Tanker = initial.Tanker };

        // Wave 1 reaches Y=330 after 27 steps. With no wave, the shot on tick 127
        // travels from X=650 or 780 to first contact at 850 - (20 + 2) = 828.
        var runsDry = fuel && !refuel;
        var last = meteors ? 126 : runsDry ? 134 : 128;
        var end = DateTimeOffset.UnixEpoch.AddMilliseconds(100 * last);
        var result = new BattleResult(id, battle.Participants, key, last, BattleResultReason.Elimination,
            first.FleetId, end);
        for (var tick = 0; tick <= last; tick++)
        {
            journey.Clock.Now = DateTimeOffset.UnixEpoch.AddMilliseconds(100 * tick);
            var snapshot = tick == 0 ? initial : host.Advance(id, tick);
            var expected = RuleMatrixExpected.Frame(result, tick, fuel, missiles, meteors, refuel);
            RuleJourney.AssertFrame(expected, snapshot);
            Assert.Equal(snapshot, frames[tick]);
            if (tick == 0)
                continue;

            foreach (var side in battle.Participants)
            {
                var response = Assert.IsType<PlayerReceipts>(host.GetReceipts(id, tick, side.PlayerId));
                var packet = packets[replies.Count];
                Assert.Equal(packet.Orders.Select(o => o.Action is Refuel && !refuel
                    ? new OrderReceipt(o, OrderStatus.Rejected, OrderRejectionReason.UnsupportedAction)
                    : new OrderReceipt(o, OrderStatus.Accepted)), response.Receipts);
                replies.Add(response);
            }
        }

        Assert.Same(frames[^1], host.Advance(id, last));
        Assert.Equal(last + 1, frames.Count);
        Assert.Equal(2 * last, packets.Count);
        Assert.Equal(result, host.GetCompletion(id)!.Result);
        Assert.Equal(new BattleCompletion(new BattleTermination(id, BattleEndReason.Victory), frames[^1]),
            host.GetCompletion(id));
        Assert.Same(frames[^1], host.GetSnapshot(id));
        host.DeliverPending();
        Assert.Equal(1, host.GetDelivery(id)!.Attempts);
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(id)!.Status);
        var recording = new RuleRecording(ready, typeof(BattleState).Module.ModuleVersionId, end,
            [.. packets], [.. replies], [.. frames]);
        recording.AssertReplay();
        Assert.All(battle.Participants, p => Assert.Null(journey.Service.GetParticipation(p.PlayerId)));
    }

    [Theory]
    [InlineData("extended-refuel")]
    [InlineData("extended-missiles-refuel")]
    [InlineData("extended-meteors-refuel")]
    [InlineData("extended-meteors-missiles-refuel")]
    public void RefuelWithoutFuelIsRejectedAtAdmissionAndCannotBypassInitialization(string name)
    {
        var journey = new RuleJourney(Options);
        var key = new RuleProfileKey(name, 1);
        var request = journey.Clock.NewRequest(1) with { AcceptedProfiles = [key] };
        Assert.Equal(OperationStatus.Invalid, journey.Service.SubmitApplication(request));
        Assert.Equal(OperationStatus.Invalid, journey.Service.SubmitApplication(request with
        {
            AcceptedProfiles = [LocalBattleSetup.Basic.Key, key]
        }));
        Assert.Null(journey.Service.GetApplication(request.ApplicationId));
        Assert.Null(journey.Service.GetParticipation(request.PlayerId));
        Assert.Null(LocalBattleSetup.Profiles.SelectCommonProfile([key], [key]));

        var full = LocalBattleSetup.FuelMeteorsMissilesRefuel;
        var names = name.Split('-');
        var invalid = full with { Key = key, Rules = [.. full.Rules.Where(r => names.Contains(r.RuleId))] };
        var battle = journey.Clock.CreateBattle() with { SelectedProfile = invalid };
        Assert.False(BattleRules.Supports(invalid));
        Assert.Throws<ArgumentException>(() => BattleWorld.Create(battle, Options));
        var allowed = invalid with
        {
            Key = new RuleProfileKey(name.Replace("extended-", "extended-fuel-", StringComparison.Ordinal), 1),
            Rules = [.. LocalBattleSetup.Fuel.Rules, .. invalid.Rules]
        };
        var world = BattleWorld.Create(battle with { SelectedProfile = allowed }, Options);
        var ready = BattleReadyMapper.FromWorld(world) with
        {
            Battle = battle,
            Ships = [.. world.Ships.Select(s => s with { Fuel = null })]
        };
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready));
        var state = new BattleState(ready);
        Assert.Throws<NotSupportedException>(() => state.Orders.OpenTick(1));
        Assert.Throws<NotSupportedException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
    }

    private sealed class Pilot(bool moves, List<RulePacket> packets) : IScenarioBot
    {
        private BotContext context = null!;
        public void Bind(BotContext binding) => context = binding;
        public void Dispose() { }

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            ShipOrder Order(ShipAction action, int slot = 1) => new(context.BattleId, context.PlayerId,
                context.FleetId, new ShipId(context.FleetId, 1), new Guid(tick * 10 + slot, 0, 0, new byte[8]), tick, action);
            // Fire outwards so the ammunition probe cannot end the battle before wave 1.
            ImmutableArray<ShipOrder> orders = (moves, tick) switch
            {
                (true, 1) => [Order(new StartMove())],
                (true, 51) => [Order(new Refuel())],
                (true, 127) => [Order(new Fire())],
                (false, 1) => [Order(new Turn(180)), Order(new Fire(), 2)],
                (false, <= 11) => [Order(new Fire())],
                _ => []
            };
            packets.Add(new RulePacket(tick, context.PlayerId, orders));
            return orders;
        }
    }
}
