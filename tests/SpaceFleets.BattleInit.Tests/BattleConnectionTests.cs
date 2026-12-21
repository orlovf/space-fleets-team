using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleConnectionTests
{
    private readonly BattleClock clock = new();
    private readonly RecordingSink sink = new();
    private readonly BattleCreated battle = BattleTestData.CreateBattle();
    private readonly BattleInitializer registry;

    public BattleConnectionTests()
    {
        registry = new BattleInitializer(clock, sink);
    }

    [Fact]
    public void UnknownBattleAndOutsiderCannotSupplyAConnection()
    {
        var id = battle.BattleId;
        var first = battle.Participants[0].PlayerId;
        Assert.Equal(ConnectionResult.NotFound, registry.Connect(id, first));
        Assert.Null(registry.GetPhase(id));

        registry.Accept(battle);
        Assert.Equal(ConnectionResult.NotParticipant, registry.Connect(id, new PlayerId(Guid.NewGuid())));
        Assert.Equal(ConnectionResult.Connected, registry.Connect(id, first));
        Assert.Equal(BattlePhase.Waiting, registry.GetPhase(id));
        Assert.Empty(sink.Notifications);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void EitherPlayerCanConnectFirstAndReplaysPreserveProgress(int firstIndex)
    {
        var id = registry.Accept(battle);
        var first = battle.Participants[firstIndex].PlayerId;
        var second = battle.Participants[1 - firstIndex].PlayerId;
        Assert.Equal(ConnectionResult.Connected, registry.Connect(id, first));
        Assert.Equal(id, registry.Accept(battle with { }));
        Assert.Equal(ConnectionResult.Duplicate, registry.Connect(id, first));
        Assert.Equal(BattlePhase.Waiting, registry.GetPhase(id));
        Assert.Equal(ConnectionResult.Started, registry.Connect(id, second));

        clock.Now = battle.ConnectDeadline.AddSeconds(1);
        registry.Expire();
        Assert.Equal(id, registry.Accept(battle with { }));
        Assert.Equal(ConnectionResult.Duplicate, registry.Connect(id, second));
        Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
        Assert.Empty(sink.Notifications);
    }

    [Theory]
    [InlineData(29999, true)]
    [InlineData(29999, false)]
    [InlineData(30000, true)]
    [InlineData(30000, false)]
    [InlineData(30001, true)]
    [InlineData(30001, false)]
    public void FinalConnectionUsesOriginalDeadlineRegardlessOfExpiryOrder(int milliseconds, bool expireFirst)
    {
        clock.Now = battle.CreatedAt.AddSeconds(10);
        var id = registry.Accept(battle);
        Assert.Equal(ConnectionResult.Connected, registry.Connect(id, battle.Participants[0].PlayerId));
        clock.Now = battle.CreatedAt.AddSeconds(25);
        Assert.Equal(id, registry.Accept(battle with { }));

        clock.Now = battle.CreatedAt.AddMilliseconds(milliseconds);
        if (expireFirst)
            registry.Expire();
        var result = registry.Connect(id, battle.Participants[1].PlayerId);
        if (!expireFirst)
            registry.Expire();

        if (milliseconds < 30000)
        {
            Assert.Equal(ConnectionResult.Started, result);
            Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
            Assert.Empty(sink.Notifications);
        }
        else
        {
            Assert.Equal(ConnectionResult.Cancelled, result);
            AssertCancelledOnce();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExpireCancelsSilentBattleOnceWithZeroOrOneConnection(bool connectFirst)
    {
        var id = registry.Accept(battle);
        if (connectFirst)
            Assert.Equal(ConnectionResult.Connected, registry.Connect(id, battle.Participants[0].PlayerId));

        clock.Now = battle.ConnectDeadline.AddTicks(-1);
        registry.Expire();
        Assert.Equal(BattlePhase.Waiting, registry.GetPhase(id));
        Assert.Empty(sink.Notifications);

        clock.Now = battle.ConnectDeadline;
        registry.Expire();
        AssertCancelledOnce();
        registry.Expire();
        Assert.Equal(id, registry.Accept(battle with { }));
        Assert.Equal(ConnectionResult.Cancelled, registry.Connect(id, battle.Participants[1].PlayerId));
        AssertCancelledOnce();
    }

    [Fact]
    public void RepeatedConnectionAtDeadlineCancelsInsteadOfAcknowledgingDuplicate()
    {
        var id = registry.Accept(battle);
        var player = battle.Participants[0].PlayerId;
        Assert.Equal(ConnectionResult.Connected, registry.Connect(id, player));
        clock.Now = battle.ConnectDeadline;
        Assert.Equal(ConnectionResult.Cancelled, registry.Connect(id, player));
        AssertCancelledOnce();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void ExpiredFirstDeliveryIsAcknowledgedAndCancelledImmediately(int lateMilliseconds)
    {
        clock.Now = battle.ConnectDeadline.AddMilliseconds(lateMilliseconds);
        Assert.Equal(battle.BattleId, registry.Accept(battle));
        AssertCancelledOnce();
        Assert.Equal(battle.BattleId, registry.Accept(battle with { }));
        registry.Expire();
        AssertCancelledOnce();
    }

    private void AssertCancelledOnce()
    {
        Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(battle.BattleId));
        Assert.Equal(new BattleTermination(battle.BattleId, BattleEndReason.ConnectionCancelled),
            Assert.Single(sink.Notifications));
    }

    private sealed class RecordingSink : IBattleTerminationSink
    {
        public List<BattleTermination> Notifications { get; } = new();

        public void Submit(BattleTermination termination) => Notifications.Add(termination);
    }
}
