using System;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.Integration.Tests;

public sealed class ConnectionWindowTests
{
    [Theory]
    [InlineData(-1, ConnectionResult.Started)]
    [InlineData(0, ConnectionResult.Cancelled)]
    [InlineData(1, ConnectionResult.Cancelled)]
    public void LastConnectionUsesOriginalDeadlineDespiteDeliveryDelayAndReplay(long offset, ConnectionResult expected)
    {
        var flow = new BattleFlow();
        var groupDeadline = flow.Now.AddSeconds(30);
        var battle = flow.CreateBattle(confirmationDelay: TimeSpan.FromSeconds(29));
        var id = battle.BattleId;
        Assert.Equal(groupDeadline, flow.Matchmaking.GetGroup(battle.GroupId)!.ConfirmationDeadline);
        Assert.Equal(groupDeadline.AddSeconds(29), battle.ConnectDeadline);

        flow.Now = battle.CreatedAt.AddSeconds(10);
        flow.Deliver(battle);
        Assert.Equal(ConnectionResult.Connected, flow.Initializer.Connect(id, battle.Participants[0].PlayerId));
        flow.Now = battle.ConnectDeadline.AddTicks(-2);
        Assert.Equal(id, flow.Initializer.Accept(battle with { }));
        flow.Now = battle.ConnectDeadline.AddTicks(offset);
        Assert.Equal(expected, flow.Initializer.Connect(id, battle.Participants[1].PlayerId));
        flow.Now = battle.ConnectDeadline.AddSeconds(1);
        flow.Initializer.Expire();
        if (expected == ConnectionResult.Started)
        {
            Assert.Equal(BattlePhase.Preparing, flow.Initializer.GetPhase(id));
            flow.AssertBusy(battle);
        }
        else
        {
            Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(id));
            Assert.All(battle.Participants, p => Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId)));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void LateFirstDeliveryCancelsWhileMatchmakingIsAwaitingAcknowledgement(long offset)
    {
        var flow = new BattleFlow();
        var battle = flow.CreateBattle();
        flow.Now = battle.ConnectDeadline.AddTicks(offset);
        flow.Deliver(battle);
        Assert.Empty(flow.Matchmaking.GetPendingBattles());
        Assert.Equal(BattlePhase.Cancelled, flow.Initializer.GetPhase(battle.BattleId));
        Assert.All(battle.Participants, p =>
        {
            Assert.Null(flow.Matchmaking.GetParticipation(p.PlayerId));
            Assert.Equal(ConnectionResult.Cancelled, flow.Initializer.Connect(battle.BattleId, p.PlayerId));
        });
        Assert.Equal(BattleDeliveryStatus.AlreadyDelivered,
            flow.Matchmaking.DeliverBattle(battle.BattleId, flow.Initializer).Status);
        Assert.Empty(flow.Bots);
    }
}
