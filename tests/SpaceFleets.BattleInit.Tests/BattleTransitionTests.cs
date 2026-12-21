using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleTransitionTests
{
    private readonly BattleClock clock = new();
    private readonly BattleCreated battle = CreateBattle();
    private readonly ConcurrentQueue<BattleTermination> sent = new();

    [Fact]
    public void RequiresClockAndNotificationSink()
    {
        Assert.Throws<ArgumentNullException>(() => new BattleInitializer(null!, new TestSink(sent.Enqueue)));
        Assert.Throws<ArgumentNullException>(() => new BattleInitializer(clock, null!));
    }

    [Fact]
    public async Task SimultaneousConnectionsAndDuplicatesStartExactlyOnce()
    {
        var registry = new BattleInitializer(clock, new TestSink(sent.Enqueue));
        var id = registry.Accept(battle);
        var players = Enumerable.Range(0, 8).Select(i => battle.Participants[i % 2].PlayerId).ToArray();

        var results = await StartTogether(players, player => registry.Connect(id, player));

        Assert.Single(results, result => result == ConnectionResult.Connected);
        Assert.Single(results, result => result == ConnectionResult.Started);
        Assert.Equal(6, results.Count(result => result == ConnectionResult.Duplicate));
        Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
        Assert.Empty(sent);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(1)]
    public async Task FinalConnectionRacingExpiryAndReplayUsesStrictDeadline(int ticks)
    {
        var registry = new BattleInitializer(clock, new TestSink(sent.Enqueue));
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        clock.Now = battle.ConnectDeadline.AddTicks(ticks);

        var results = await StartTogether(new[] { 0, 1, 2, 3 }, operation =>
        {
            if (operation == 0)
                return (ConnectionResult?)registry.Connect(id, battle.Participants[1].PlayerId);
            if (operation == 1)
                Assert.Equal(id, registry.Accept(battle with { }));
            else
                registry.Expire();
            return null;
        });

        if (ticks < 0)
        {
            Assert.Equal(ConnectionResult.Started, results[0]);
            Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
            Assert.Empty(sent);
        }
        else
        {
            Assert.Equal(ConnectionResult.Cancelled, results[0]);
            Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(id));
            Assert.Equal(new BattleTermination(id, BattleEndReason.ConnectionCancelled), Assert.Single(sent));
        }
    }

    [Fact]
    public async Task LostAcknowledgementIsRetriedOnceWithoutRepeatingTheTransition()
    {
        var registry = new BattleInitializer(clock, new TestSink(message =>
        {
            sent.Enqueue(message);
            if (sent.Count == 1)
                throw new InvalidOperationException("Lost acknowledgement.");
        }));
        var id = registry.Accept(battle);
        var other = CreateBattle();
        registry.Accept(other);
        clock.Now = battle.ConnectDeadline;
        registry.Expire();

        Assert.Equal(2, sent.Count);
        var failed = sent.First();
        Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(id));
        Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(other.BattleId));
        Assert.Equal(id, registry.Accept(battle));
        Assert.Equal(ConnectionResult.Cancelled, registry.Connect(id, battle.Participants[0].PlayerId));
        Assert.Equal(2, sent.Count);

        await StartTogether(new[] { 0, 1, 2 }, _ =>
        {
            registry.Expire();
            return sent.Count;
        });
        registry.Expire();
        Assert.Equal(3, sent.Count);
        Assert.Equal(failed, sent.Last());
        Assert.Equal(2, sent.Distinct().Count());
    }

    [Fact]
    public async Task BlockedSinkDoesNotHoldRegistryLockOrAllowAnotherSend()
    {
        var timeout = TimeSpan.FromSeconds(10);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var registry = new BattleInitializer(clock, new TestSink(message =>
        {
            sent.Enqueue(message);
            entered.TrySetResult();
            if (!release.Wait(timeout))
                throw new TimeoutException();
        }));
        var id = registry.Accept(battle);
        clock.Now = battle.ConnectDeadline;
        var delivery = Task.Run(registry.Expire);
        try
        {
            await entered.Task.WaitAsync(timeout);
            await Task.Run(() =>
            {
                Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(id));
                registry.Expire();
                var other = CreateBattle() with { CreatedAt = clock.Now, ConnectDeadline = clock.Now.AddSeconds(30) };
                registry.Accept(other);
                Assert.Equal(ConnectionResult.Connected, registry.Connect(other.BattleId, other.Participants[0].PlayerId));
            }).WaitAsync(timeout);
        }
        finally
        {
            release.Set();
            await delivery.WaitAsync(timeout);
        }

        registry.Expire();
        Assert.Single(sent);
    }
}
