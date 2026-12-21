using System;
using System.Collections.Concurrent;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleIngressTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    [Fact]
    public async Task InterruptedCompletionPreservesCancellationAndReleasesNextExpiry()
    {
        using var releaseState = new ManualResetEventSlim();
        using var releaseIngress = new ManualResetEventSlim();
        using var allowDelivery = new ManualResetEventSlim();
        var clock = new PausingClock(releaseState);
        var sent = new ConcurrentQueue<BattleTermination>();
        var attempts = 0;
        var registry = new BattleInitializer(clock, new TestSink(message =>
        {
            Interlocked.Increment(ref attempts);
            if (!allowDelivery.Wait(Timeout))
                throw new TimeoutException();
            sent.Enqueue(message);
        }));
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        clock.Now = battle.CreatedAt.AddSeconds(1);
        var later = CreateBattle() with { CreatedAt = clock.Now, ConnectDeadline = clock.Now.AddSeconds(30) };
        var stateHeld = clock.ObserveNextRead(pause: true);
        var other = StartWorker(() => registry.Accept(later));
        try
        {
            await stateHeld.WaitAsync(Timeout);
            clock.Now = battle.ConnectDeadline;
            var received = clock.ObserveNextRead();
            var connection = StartWorker(() => registry.Connect(id, battle.Participants[0].PlayerId));
            await received.WaitAsync(Timeout);
            var ingressHeld = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            clock.BeforeRead = () =>
            {
                ingressHeld.SetResult();
                if (!releaseIngress.Wait(Timeout + Timeout))
                    throw new TimeoutException();
            };
            var expiry = StartWorker(registry.Expire);
            await ingressHeld.Task.WaitAsync(Timeout);
            releaseState.Set();
            await other.Done.WaitAsync(Timeout);
            Assert.True(SpinWait.SpinUntil(() => registry.GetPhase(id) == BattlePhase.Cancelled, Timeout));
            WaitUntilBlocked(connection.Thread);
            connection.Thread.Interrupt();
            await connection.Done.WaitAsync(Timeout);
            Assert.Equal(1, attempts);
            Assert.Empty(sent);
            allowDelivery.Set();
            releaseIngress.Set();
            await expiry.Done.WaitAsync(Timeout);
            await StartWorker(registry.Expire).Done.WaitAsync(Timeout);
            Assert.Equal(2, attempts);
            Assert.Equal(BattlePhase.Waiting, registry.GetPhase(later.BattleId));
            Assert.Equal(new BattleTermination(id, BattleEndReason.ConnectionCancelled), Assert.Single(sent));
        }
        finally
        {
            releaseState.Set();
            releaseIngress.Set();
            allowDelivery.Set();
        }
    }

    [Fact]
    public async Task RegistrationSerializesTimeSamplingWithTicketAssignment()
    {
        using var release = new ManualResetEventSlim();
        var clock = new PausingClock(release);
        var registry = new BattleInitializer(clock, new TestSink(_ => { }));
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        clock.Now = battle.ConnectDeadline.AddMilliseconds(-1);

        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        clock.BeforeRead = () =>
        {
            entered.SetResult();
            if (!release.Wait(Timeout))
                throw new TimeoutException();
        };
        var expiry = Task.Run(registry.Expire);
        try
        {
            await entered.Task.WaitAsync(Timeout);
            var received = clock.ObserveNextRead();
            var connection = StartWorker(() =>
                Assert.Equal(ConnectionResult.Cancelled, registry.Connect(id, battle.Participants[1].PlayerId)));
            WaitUntilBlocked(connection.Thread);
            Assert.False(received.IsCompleted);
            clock.Now = battle.ConnectDeadline;
            release.Set();
            await expiry.WaitAsync(Timeout);
            await connection.Done.WaitAsync(Timeout);
            Assert.Equal(battle.ConnectDeadline, await received.WaitAsync(Timeout));
            Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(id));
        }
        finally
        {
            release.Set();
        }
    }

    [Fact]
    public async Task InterruptedWaiterCannotAdvancePastPausedClockRead()
    {
        using var release = new ManualResetEventSlim();
        var clock = new PausingClock(release);
        var registry = new BattleInitializer(clock, new TestSink(_ => { }));
        var entered = clock.ObserveNextRead(pause: true);
        var first = StartWorker(registry.Expire);
        try
        {
            await entered.WaitAsync(Timeout);
            var interrupted = StartWorker(registry.Expire);
            WaitUntilBlocked(interrupted.Thread);
            interrupted.Thread.Interrupt();
            await Assert.ThrowsAsync<ThreadInterruptedException>(() => interrupted.Done.WaitAsync(Timeout));
        }
        finally
        {
            release.Set();
        }
        await first.Done.WaitAsync(Timeout);
        await StartWorker(registry.Expire).Done.WaitAsync(Timeout);
    }

    [Fact]
    public async Task InterruptedWaiterDoesNotSkipEarlierTickets()
    {
        using var release = new ManualResetEventSlim();
        var clock = new PausingClock(release);
        var registry = new BattleInitializer(clock, new TestSink(_ => { }));
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        var entered = clock.ObserveNextRead(pause: true);
        var blocker = Task.Run(() => registry.Accept(CreateBattle()));
        try
        {
            await entered.WaitAsync(Timeout);
            var first = StartWorker(registry.Expire);
            WaitUntilBlocked(first.Thread);
            var second = StartWorker(() =>
                Assert.Equal(ConnectionResult.Connected, registry.Connect(id, battle.Participants[0].PlayerId)));
            WaitUntilBlocked(second.Thread);
            var interrupted = StartWorker(() => registry.Connect(id, battle.Participants[1].PlayerId));
            WaitUntilBlocked(interrupted.Thread);
            interrupted.Thread.Interrupt();
            await Assert.ThrowsAsync<ThreadInterruptedException>(() => interrupted.Done.WaitAsync(Timeout));
            release.Set();
            await Task.WhenAll(first.Done, second.Done).WaitAsync(Timeout);
            var last = StartWorker(() =>
                Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[1].PlayerId)));
            await last.Done.WaitAsync(Timeout);
        }
        finally
        {
            release.Set();
            await blocker.WaitAsync(Timeout);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReentrantClockCannotWaitOnItsOwnTicket(bool registering)
    {
        using var release = new ManualResetEventSlim();
        var clock = new PausingClock(release);
        var registry = new BattleInitializer(clock, new TestSink(_ => { }));
        clock.BeforeRead = registry.Expire;
        var outer = StartWorker(() =>
        {
            if (registering)
                registry.Accept(CreateBattle());
            else
                registry.Expire();
        });
        await Assert.ThrowsAsync<InvalidOperationException>(() => outer.Done.WaitAsync(Timeout));
        await StartWorker(registry.Expire).Done.WaitAsync(Timeout);
    }

    private static (Thread Thread, Task Done) StartWorker(Action action)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                action();
                done.SetResult();
            }
            catch (Exception error)
            {
                done.SetException(error);
            }
        })
        { IsBackground = true };
        thread.Start();
        return (thread, done.Task);
    }

    private static void WaitUntilBlocked(Thread worker) =>
        Assert.True(SpinWait.SpinUntil(() => (worker.ThreadState & ThreadState.WaitSleepJoin) != 0, Timeout));

    [Theory]
    [InlineData(false, -1)]
    [InlineData(true, -1)]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    public async Task QueuedConnectionKeepsReceiptTimeAndPrecedesLaterExpiry(bool queueEarlyExpiry, int offset)
    {
        using var release = new ManualResetEventSlim();
        var clock = new PausingClock(release);
        var sent = new ConcurrentQueue<BattleTermination>();
        var registry = new BattleInitializer(clock, new TestSink(sent.Enqueue));
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        var last = battle.Participants[1].PlayerId;

        // Hold the registry independently of ingress so callers can finish registration.
        clock.Now = battle.ConnectDeadline.AddMilliseconds(-2);
        var entered = clock.ObserveNextRead(pause: true);
        var other = CreateBattle() with { CreatedAt = clock.Now, ConnectDeadline = clock.Now.AddSeconds(30) };
        var blocker = Task.Run(() => registry.Accept(other));
        Task earlier = Task.CompletedTask;
        Task<ConnectionResult> connection;
        Task expiry;
        try
        {
            await entered.WaitAsync(Timeout);
            if (queueEarlyExpiry)
            {
                var earlyRead = clock.ObserveNextRead();
                earlier = Task.Run(registry.Expire);
                Assert.Equal(clock.Now, await earlyRead.WaitAsync(Timeout));
            }
            clock.Now = battle.ConnectDeadline.AddMilliseconds(offset);
            var received = clock.ObserveNextRead();
            connection = Task.Run(() => registry.Connect(id, last));
            Assert.Equal(clock.Now, await received.WaitAsync(Timeout));

            clock.Now = battle.ConnectDeadline;
            var checkedAt = clock.ObserveNextRead();
            expiry = Task.Run(registry.Expire);
            Assert.Equal(clock.Now, await checkedAt.WaitAsync(Timeout));
            Assert.False(connection.IsCompleted);
            Assert.False(expiry.IsCompleted);
            clock.Now = battle.ConnectDeadline.AddMilliseconds(1);
        }
        finally
        {
            release.Set();
            await blocker.WaitAsync(Timeout);
        }

        await earlier.WaitAsync(Timeout);
        var result = await connection.WaitAsync(Timeout);
        await expiry.WaitAsync(Timeout);
        if (offset < 0)
        {
            Assert.Equal(ConnectionResult.Started, result);
            Assert.Equal(ConnectionResult.Duplicate, registry.Connect(id, last));
            Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
            Assert.Empty(sent);
        }
        else
        {
            Assert.Equal(ConnectionResult.Cancelled, result);
            Assert.Equal(ConnectionResult.Cancelled, registry.Connect(id, last));
            Assert.Equal(BattlePhase.Cancelled, registry.GetPhase(id));
            Assert.Equal(new BattleTermination(id, BattleEndReason.ConnectionCancelled), Assert.Single(sent));
        }
    }

    [Fact]
    public async Task ExpiryCannotOvertakeConnectionPausedAfterSamplingTime()
    {
        using var release = new ManualResetEventSlim();
        var clock = new PausingClock(release);
        var sent = new ConcurrentQueue<BattleTermination>();
        var registry = new BattleInitializer(clock, new TestSink(sent.Enqueue));
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        clock.Now = battle.ConnectDeadline.AddTicks(-1);
        var received = clock.ObserveNextRead(pause: true);
        var connection = Task.Run(() => registry.Connect(id, battle.Participants[1].PlayerId));
        Task expiry;
        try
        {
            Assert.Equal(clock.Now, await received.WaitAsync(Timeout));
            clock.Now = battle.ConnectDeadline;
            var checkedAt = clock.ObserveNextRead();
            var worker = StartWorker(registry.Expire);
            expiry = worker.Done;
            WaitUntilBlocked(worker.Thread);
            Assert.False(checkedAt.IsCompleted);
            release.Set();
            Assert.Equal(clock.Now, await checkedAt.WaitAsync(Timeout));
        }
        finally
        {
            release.Set();
        }

        Assert.Equal(ConnectionResult.Started, await connection.WaitAsync(Timeout));
        await expiry.WaitAsync(Timeout);
        Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
        Assert.Empty(sent);
    }

    [Fact]
    public async Task FailedClockReadDoesNotBlockSubsequentOperations()
    {
        var clock = new FailingClock();
        var registry = new BattleInitializer(clock, new TestSink(_ => { }));
        var battle = CreateBattle();
        var id = registry.Accept(battle);
        clock.Fail = true;
        Assert.Throws<InvalidOperationException>(registry.Expire);
        clock.Fail = false;
        var connection = Task.Run(() => registry.Connect(id, battle.Participants[0].PlayerId));
        Assert.Equal(ConnectionResult.Connected, await connection.WaitAsync(Timeout));
    }

    private sealed class FailingClock : TimeProvider
    {
        internal bool Fail { get; set; }

        public override DateTimeOffset GetUtcNow() =>
            Fail ? throw new InvalidOperationException() : DateTimeOffset.UnixEpoch;
    }

    private sealed class PausingClock(ManualResetEventSlim release) : TimeProvider
    {
        private Action<DateTimeOffset>? onRead;
        internal Action? BeforeRead;
        internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;

        internal Task<DateTimeOffset> ObserveNextRead(bool pause = false)
        {
            var receipt = new TaskCompletionSource<DateTimeOffset>(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref onRead, time =>
            {
                receipt.SetResult(time);
                if (pause && !release.Wait(Timeout + Timeout))
                    throw new TimeoutException("The earlier operation was not released.");
            });
            return receipt.Task;
        }

        public override DateTimeOffset GetUtcNow()
        {
            Interlocked.Exchange(ref BeforeRead, null)?.Invoke();
            var now = Now;
            Interlocked.Exchange(ref onRead, null)?.Invoke(now);
            return now;
        }
    }
}
