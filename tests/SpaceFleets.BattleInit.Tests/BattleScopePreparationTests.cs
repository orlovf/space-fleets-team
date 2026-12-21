using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleScopePreparationTests
{
    private readonly BattleClock clock = new();
    private readonly List<BattleTermination> sent = new();
    private readonly BattleInitializer registry;
    private readonly BattleCreated battle = CreateBattle();

    public BattleScopePreparationTests() =>
        registry = new BattleInitializer(clock, new TestSink(sent.Add));

    [Fact]
    public void NoScopeBeforeStartOrAfterTimeout()
    {
        var factory = Factory((_, _) => throw new FormatException());
        var id = battle.BattleId;
        Assert.Throws<ArgumentNullException>(() => registry.CreateScope(id, null!));
        Assert.Throws<KeyNotFoundException>(() => registry.CreateScope(id, factory));
        registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        Assert.Throws<InvalidOperationException>(() => registry.CreateScope(id, factory));
        clock.Now = battle.ConnectDeadline;
        registry.Expire();
        Assert.Throws<InvalidOperationException>(() => registry.CreateScope(id, factory));
        Assert.Single(sent);
    }

    [Fact]
    public void OnlyOneCallerCreatesTheScopeAndReplaysCannotReopenIt()
    {
        Start(battle);
        var id = battle.BattleId;
        var source = new Key<BattleCreated>("source");
        var factory = Factory((scope, snapshot) => scope.Register(source, () => snapshot));
        using var created = registry.CreateScope(id, factory);
        Assert.Same(battle, created.Resolve(source));
        Assert.Equal(id, registry.Accept(battle with { }));
        Assert.Equal(ConnectionResult.Duplicate, registry.Connect(id, battle.Participants[1].PlayerId));
        Assert.Throws<InvalidOperationException>(() => registry.CreateScope(id, factory));
        Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
    }

    [Fact]
    public void FailedPreparationDoesNotSendAFalseTimeoutOrRestart()
    {
        Start(battle);
        var factory = Factory((_, _) => throw new FormatException());
        var id = battle.BattleId;
        Assert.Throws<FormatException>(() => registry.CreateScope(id, factory));
        clock.Now = battle.ConnectDeadline;
        registry.Expire();
        registry.Accept(battle);
        Assert.Equal(ConnectionResult.Duplicate, registry.Connect(id, battle.Participants[0].PlayerId));
        Assert.Throws<InvalidOperationException>(() => registry.CreateScope(id, factory));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task BuildingOneScopeDoesNotHoldTheRegistryOrAllowADuplicate()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var key = new Key<BattleId>("id");
        var factory = Factory((scope, snapshot) =>
        {
            if (snapshot.BattleId == battle.BattleId)
            {
                entered.SetResult();
                if (!release.Wait(timeout))
                    throw new TimeoutException();
            }
            scope.Register(key, () => snapshot.BattleId);
        });
        Start(battle);
        var building = Task.Run(() => registry.CreateScope(battle.BattleId, factory));
        try
        {
            await entered.Task.WaitAsync(timeout);
            await Task.Run(() =>
            {
                Assert.Throws<InvalidOperationException>(() => registry.CreateScope(battle.BattleId, factory));
                var other = CreateBattle();
                Start(other);
                using var second = registry.CreateScope(other.BattleId, factory);
                Assert.Equal(other.BattleId, second.Resolve(key));
            }).WaitAsync(timeout);
        }
        finally
        {
            release.Set();
            using var first = await building.WaitAsync(timeout);
            Assert.Equal(battle.BattleId, first.Resolve(key));
        }
    }

    private void Start(BattleCreated snapshot)
    {
        registry.Accept(snapshot);
        registry.Connect(snapshot.BattleId, snapshot.Participants[0].PlayerId);
        Assert.Equal(ConnectionResult.Started, registry.Connect(snapshot.BattleId, snapshot.Participants[1].PlayerId));
    }

    private static BattleScopeFactory Factory(Action<BattleScope, BattleCreated> configure) =>
        new(configure, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>
        {
            [("fuel", 1)] = (_, _) => { }
        });
}
