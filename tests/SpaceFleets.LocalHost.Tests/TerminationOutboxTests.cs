using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using SpaceFleets.Matchmaking;
using Xunit;

namespace SpaceFleets.LocalHost.Tests;

public sealed class TerminationOutboxTests
{
    private static readonly BattleTermination First = new(new BattleId(Guid.NewGuid()), BattleEndReason.InitializationFailed);
    private static readonly BattleTermination Second = new(new BattleId(Guid.NewGuid()), BattleEndReason.SimulationFailed);

    [Fact]
    public void InvalidInputCannotReserveABattle()
    {
        Assert.Throws<ArgumentNullException>(() => new TerminationOutbox((MatchmakingService)null!));
        Assert.Throws<ArgumentNullException>(() => new TerminationOutbox((Func<BattleTermination, OperationStatus>)null!));
        var outbox = new TerminationOutbox(_ => OperationStatus.Applied);
        Assert.Throws<ArgumentNullException>(() => outbox.Record(null!));
        Assert.Throws<ArgumentException>(() => outbox.Record(First with { BattleId = default }));
        Assert.Throws<ArgumentException>(() => outbox.Record(First with { Reason = (BattleEndReason)999 }));
        Assert.Null(outbox.Get(First.BattleId));
        Assert.Null(outbox.Get(default));
    }

    [Fact]
    public void FirstReasonIsImmutableBeforeAndAfterConfirmation()
    {
        var sent = new List<BattleTermination>();
        var outbox = new TerminationOutbox(message =>
        {
            sent.Add(message);
            return OperationStatus.Applied;
        });
        var conflict = First with { Reason = BattleEndReason.Draw };
        outbox.Record(First);
        outbox.Record(First with { });
        Assert.Throws<InvalidOperationException>(() => outbox.Record(conflict));
        var initial = outbox.Get(First.BattleId);
        Assert.Empty(sent);
        outbox.DeliverPending();
        Assert.Equal(new TerminationDelivery(First), initial);
        Assert.Throws<InvalidOperationException>(() => outbox.Record(conflict));
        outbox.Record(First);
        outbox.DeliverPending();
        Assert.Equal(First, Assert.Single(sent));
        Assert.Equal(new TerminationDelivery(First, 1, OperationStatus.Applied), outbox.Get(First.BattleId));
    }

    [Theory]
    [InlineData(OperationStatus.Conflict)]
    [InlineData(OperationStatus.NotFound)]
    [InlineData(OperationStatus.Invalid)]
    public void UnconfirmedStatusAndExceptionCanBeRetried(OperationStatus status)
    {
        var failure = new TimeoutException();
        var calls = 0;
        var outbox = new TerminationOutbox(_ => ++calls switch
        {
            1 => status,
            2 => throw failure,
            _ => OperationStatus.Duplicate
        });
        outbox.Record(First);
        outbox.DeliverPending();
        Assert.Equal(new TerminationDelivery(First, 1, status), outbox.Get(First.BattleId));
        outbox.DeliverPending();
        Assert.Equal(new TerminationDelivery(First, 2, Error: failure), outbox.Get(First.BattleId));
        outbox.DeliverPending();
        outbox.DeliverPending();
        Assert.Equal(3, calls);
        Assert.Equal(new TerminationDelivery(First, 3, OperationStatus.Duplicate), outbox.Get(First.BattleId));
    }

    [Fact]
    public void NestedSweepDoesNotResendOrConsumeNewRecords()
    {
        var sent = new List<BattleTermination>();
        TerminationOutbox outbox = null!;
        outbox = new TerminationOutbox(message =>
        {
            sent.Add(message);
            if (sent.Count == 1)
            {
                outbox.Record(Second);
                outbox.DeliverPending();
            }
            return OperationStatus.Applied;
        });
        outbox.Record(First);
        outbox.DeliverPending();
        Assert.Equal(First, Assert.Single(sent));
        Assert.Equal(new TerminationDelivery(Second), outbox.Get(Second.BattleId));
        outbox.DeliverPending();
        Assert.Equal(new[] { First, Second }, sent);
    }

    [Fact]
    public void InterruptedReceiverDoesNotLoseEitherNotification()
    {
        using var signal = new ManualResetEvent(false);
        var calls = 0;
        var outbox = new TerminationOutbox(_ =>
        {
            if (++calls == 1)
            {
                Thread.CurrentThread.Interrupt();
                throw new TimeoutException();
            }
            if (calls == 2)
                signal.WaitOne(TimeSpan.FromSeconds(1)); // Observe the deferred interrupt in the next receiver.
            return OperationStatus.Applied;
        });
        outbox.Record(First);
        outbox.Record(Second);
        Exception? escaped = null;
        var thread = new Thread(() => escaped = Record.Exception(outbox.DeliverPending)) { IsBackground = true };
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(10)));
        Assert.Null(escaped);
        var errors = new[] { outbox.Get(First.BattleId)!.Error, outbox.Get(Second.BattleId)!.Error };
        Assert.Contains(errors, error => error is TimeoutException);
        Assert.Contains(errors, error => error is ThreadInterruptedException);
        outbox.DeliverPending();
        Assert.Equal(new TerminationDelivery(First, 2, OperationStatus.Applied), outbox.Get(First.BattleId));
        Assert.Equal(new TerminationDelivery(Second, 2, OperationStatus.Applied), outbox.Get(Second.BattleId));
    }

    [Fact]
    public async Task SlowReceiverDoesNotHoldRegistryOrAllowOverlappingDelivery()
    {
        var timeout = TimeSpan.FromSeconds(10);
        using var release = new ManualResetEventSlim();
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        var outbox = new TerminationOutbox(_ =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                started.SetResult();
                if (!release.Wait(timeout))
                    throw new TimeoutException();
            }
            return OperationStatus.Applied;
        });
        outbox.Record(First);
        var sweep = Task.Run(outbox.DeliverPending);
        try
        {
            await started.Task.WaitAsync(timeout);
            outbox.Record(Second);
            outbox.DeliverPending();
            Assert.Equal(1, Volatile.Read(ref calls));
            Assert.Equal(new TerminationDelivery(First), outbox.Get(First.BattleId));
        }
        finally
        {
            release.Set();
            await sweep.WaitAsync(timeout);
        }
        Assert.True(outbox.Get(First.BattleId)!.IsConfirmed);
        outbox.DeliverPending();
        Assert.Equal(2, calls);
        Assert.True(outbox.Get(Second.BattleId)!.IsConfirmed);
    }
}
