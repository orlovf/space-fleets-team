using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class InterleavedBattleTests
{
    [Fact]
    public void FirstVictoryReleasesOnlyItsPlayersWhileSecondBattleContinuesToDraw()
    {
        var flow = new BattleFlow();
        flow.Initializer.SetupOptions = new BattleSetupOptions(ShipsPerFleet: 1);
        var first = flow.CreateBattle(limited: false);
        var second = flow.CreateBattle(3, limited: false);
        var pilots = new List<Pilot>();
        Pilot CreatePilot(bool left)
        {
            var pilot = new Pilot(first.BattleId, left);
            pilots.Add(pilot);
            return pilot;
        }

        var factory = LocalBattleSetup.CreateFactory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [first.Participants[0].Bot] = () => CreatePilot(true),
            [first.Participants[1].Bot] = () => CreatePilot(false)
        }));
        var host = new BattleHost(flow.Initializer, factory, flow.Matchmaking.Terminate, flow);
        foreach (var battle in new[] { first, second })
        {
            flow.Deliver(battle);
            flow.ConnectBoth(battle);
            Assert.True(host.PrepareAndStart(battle.BattleId));
            flow.AssertBusy(battle);
        }

        var ongoing = Assert.IsType<BattleSnapshot>(host.GetSnapshot(second.BattleId));
        for (var tick = 1; tick <= 27; tick++)
        {
            var leading = host.Advance(first.BattleId, tick);
            Assert.Null(leading.Result);
            Assert.Equal(first.BattleId, Assert.Single(leading.Rockets).Id.BattleId);
            Assert.Same(ongoing, host.GetSnapshot(second.BattleId));

            ongoing = host.Advance(second.BattleId, tick);
            Assert.Null(ongoing.Result);
            Assert.Equal(tick < 4 ? 0 : 2, ongoing.Rockets.Length);
            Assert.All(ongoing.Rockets, rocket => Assert.Equal(second.BattleId, rocket.Id.BattleId));
            Assert.Same(leading, host.GetSnapshot(first.BattleId));
        }

        var victory = host.Advance(first.BattleId, 28);
        Assert.Equal(new BattleResult(first.BattleId, first.Participants, first.SelectedProfile.Key,
            28, BattleResultReason.Elimination, first.Participants[0].FleetId, flow.Now), victory.Result);
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(first.BattleId)!.Status);
        Assert.All(first.Participants, p => Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId)));
        Assert.Equal(4, pilots.Count);
        Assert.All(pilots, pilot => Assert.Equal(pilot.Id == first.BattleId ? 1 : 0, pilot.Disposals));
        Assert.Same(ongoing, host.GetSnapshot(second.BattleId));
        Assert.Null(host.GetCompletion(second.BattleId));
        Assert.Null(host.GetDelivery(second.BattleId));
        flow.AssertBusy(second);

        for (var tick = 28; tick <= 30; tick++)
            Assert.Null(host.Advance(second.BattleId, tick).Result);
        var draw = host.Advance(second.BattleId, 31);
        Assert.Equal(new BattleResult(second.BattleId, second.Participants, second.SelectedProfile.Key,
            31, BattleResultReason.MutualDestruction, null, flow.Now), draw.Result);
        Assert.Equal(OperationStatus.Applied, host.GetDelivery(second.BattleId)!.Status);
        Assert.All(second.Participants, p => Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId)));
        Assert.All(pilots, pilot => Assert.Equal(1, pilot.Disposals));
        Assert.Same(victory, host.GetCompletion(first.BattleId)!.Snapshot);
        Assert.Same(draw, host.GetCompletion(second.BattleId)!.Snapshot);
    }

    private sealed class Pilot(BattleId first, bool left) : IScenarioBot
    {
        // The same order id is valid for different senders and battles.
        private static readonly Guid FireId = new("00000000-0000-0000-0000-000000000001");
        private BotContext context = null!;
        internal BattleId Id => context.BattleId;
        internal int Disposals { get; private set; }

        public void Bind(BotContext binding) => context = binding;

        public ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous)
        {
            var tick = previous.Tick + 1;
            if (Id == first ? !left || tick != 1 : tick != 4)
                return [];
            return [new ShipOrder(Id, context.PlayerId, context.FleetId,
                new ShipId(context.FleetId, 1), FireId, tick, new Fire())];
        }

        public void Dispose() => Disposals++;
    }
}
