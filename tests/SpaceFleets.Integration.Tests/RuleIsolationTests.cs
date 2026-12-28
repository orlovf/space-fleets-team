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

public sealed class RuleIsolationTests
{
    [Fact]
    public void IdenticalOrderIdsDoNotShareResourcesFlightsOrParticipantLifetimes()
    {
        var options = new BattleSetupOptions(ShipsPerFleet: 1, Seed: 2);
        var journey = new RuleJourney(options);
        var first = journey.Match(LocalBattleSetup.FuelRefuel.Key);
        var second = journey.Match(LocalBattleSetup.FuelMeteorsMissilesRefuel.Key, 3);
        var a = first.BattleId;
        var b = second.BattleId;
        var disposed = new List<BattleId>();
        var packets = new List<RulePacket>();
        var frames = new List<BattleSnapshot>();
        var replies = new List<PlayerReceipts>();
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [first.Participants[0].Bot] = () => new Pilot(true, a, disposed, packets),
            [first.Participants[1].Bot] = () => new Pilot(false, a, disposed, packets)
        });
        var host = new BattleHost(journey.Initializer, LocalBattleSetup.CreateFactory(bots),
            journey.Service.Terminate, journey.Clock);
        Assert.True(host.PrepareAndStart(a));
        Assert.True(host.PrepareAndStart(b));
        frames.Add(Assert.IsType<BattleSnapshot>(host.GetSnapshot(a)));
        frames.Add(Assert.IsType<BattleSnapshot>(host.GetSnapshot(b)));

        BattleSnapshot Step(BattleCreated battle, int tick)
        {
            var frame = host.Advance(battle.BattleId, tick);
            frames.Add(frame);
            foreach (var side in battle.Participants)
                replies.Add(Assert.IsType<PlayerReceipts>(host.GetReceipts(battle.BattleId, tick, side.PlayerId)));
            return frame;
        }

        for (var tick = 1; tick <= 67; tick++)
        {
            var left = Step(first, tick);
            var right = Step(second, tick);
            if (tick != 51)
                continue;

            // Both pilots reach X=400 in 50 steps and each draws 30 before firing.
            foreach (var snapshot in new[] { left, right })
            {
                var rocket = Assert.Single(snapshot.Rockets);
                Assert.Equal(new RocketId(snapshot.BattleId, snapshot.Ships[0].PlayerId, OrderId(3)), rocket.Id);
                Assert.Equal(425, rocket.X);
                Assert.Equal(79, snapshot.Ships[0].Fuel);
                Assert.Equal(270, snapshot.Tanker!.Stock);
            }
            Assert.Null(left.Ships[0].Missiles);
            Assert.Equal(9, right.Ships[0].Missiles);
        }

        var before = host.GetSnapshot(b)!;
        Assert.Equal(63, before.Ships[0].Fuel);
        Assert.Equal(270, before.Tanker!.Stock);
        Assert.Empty(disposed);
        // The stationary target is hit at X=850-22. Its counterpart in B has moved north.
        var finalA = Step(first, 68);
        Assert.Equal(first.Participants[0].FleetId, finalA.Result!.WinnerFleetId);
        Assert.Equal(828, Assert.Single(finalA.RocketPaths).End.X);
        Assert.Equal(249, finalA.Tanker!.Stock);
        Assert.Equal(new[] { a, a }, disposed);
        Assert.Same(before, host.GetSnapshot(b));
        Assert.Null(host.GetCompletion(b));
        Reapply(journey, first, 1);
        Assert.All(second.Participants, p => Assert.Equal(new PlayerParticipation(null, b),
            journey.Service.GetParticipation(p.PlayerId)));

        var next = Step(second, 68);
        Assert.Equal(850, Assert.Single(next.Rockets).X);
        Assert.Equal(62, next.Ships[0].Fuel);
        Assert.Equal(9, next.Ships[0].Missiles);
        Assert.Equal(270, next.Tanker!.Stock);
        // At X=490 the second pilot can still draw 30 and spend one more missile.
        var refill = Step(second, 69);
        Assert.Equal(91, refill.Ships[0].Fuel);
        Assert.Equal(8, refill.Ships[0].Missiles);
        Assert.Equal(240, refill.Tanker!.Stock);
        for (var tick = 70; tick < 100; tick++)
            Assert.Empty(Step(second, tick).Meteors);

        var finalB = Step(second, 100);
        Assert.Equal(second.Participants[0].FleetId, finalB.Result!.WinnerFleetId);
        Assert.Equal(60, finalB.Ships[0].Fuel);
        Assert.Equal(8, finalB.Ships[0].Missiles);
        Assert.Equal(240, finalB.Tanker!.Stock);
        Assert.Equal(new[] { 150d, 850d }, finalB.MeteorPaths.Select(p => p.Start.X));
        Assert.Equal(new MeteorId(b, 1, 0), Assert.Single(finalB.Meteors).Id);
        var impact = Assert.Single(finalB.Events, e => e.MeteorId == new MeteorId(b, 1, 1)
            && e.Cause == DestructionCause.MeteorImpact);
        Assert.Equal(0d, impact.ContactFraction);
        Assert.Equal(new[] { a, a, b, b }, disposed);
        Assert.Same(finalA, host.GetSnapshot(a));
        Reapply(journey, second, 3);

        // The players are disjoint, even though the two histories reuse order IDs.
        foreach (var battle in new[] { first, second })
        {
            var ready = BattleReadyMapper.FromWorld(BattleWorld.Create(battle, options));
            bool Own(PlayerId sender) => battle.Participants.Any(side => side.PlayerId == sender);
            var log = new RuleRecording(ready, typeof(BattleState).Module.ModuleVersionId, journey.Clock.Now,
                [.. packets.Where(p => Own(p.Sender))], [.. replies.Where(r => Own(r.Sender))],
                [.. frames.Where(f => f.BattleId == battle.BattleId)]);
            log.AssertReplay();
        }
    }

    private static void Reapply(RuleJourney journey, BattleCreated battle, int firstPlayer)
    {
        foreach (var participant in battle.Participants)
        {
            Assert.Null(journey.Service.GetParticipation(participant.PlayerId));
            var request = journey.Clock.NewRequest(firstPlayer++) with { AcceptedProfiles = [battle.SelectedProfile.Key] };
            Assert.Equal(participant.PlayerId, request.PlayerId);
            Assert.Equal(OperationStatus.Applied, journey.Service.SubmitApplication(request));
        }
    }

    private static Guid OrderId(int number) => new(number, 0, 0, new byte[8]);

    private sealed class Pilot(bool attacker, BattleId first, List<BattleId> disposed, List<RulePacket> packets) : IScenarioBot
    {
        private BotContext context = null!;
        public void Bind(BotContext binding) => context = binding;
        public void Dispose() => disposed.Add(context.BattleId);

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            ShipOrder Order(int id, ShipAction action) => new(context.BattleId, context.PlayerId,
                context.FleetId, new ShipId(context.FleetId, 1), OrderId(id), tick, action);
            ImmutableArray<ShipOrder> orders = (attacker, tick, context.BattleId == first) switch
            {
                (true, 1, _) => [Order(1, new StartMove())],
                (false, 1, false) => [Order(6, new Turn(-90)), Order(7, new StartMove())],
                (true, 51, _) => [Order(2, new Refuel()), Order(3, new Fire())],
                (true, 52, true) => [Order(4, new Refuel())],
                (true, 69, false) => [Order(4, new Refuel()), Order(5, new Fire())],
                _ => []
            };
            packets.Add(new RulePacket(tick, context.PlayerId, orders));
            return orders;
        }
    }
}
