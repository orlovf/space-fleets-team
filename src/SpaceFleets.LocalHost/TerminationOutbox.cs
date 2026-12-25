using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;

namespace SpaceFleets.LocalHost;

// Immutable snapshot of the last completed attempt. Both outcome fields are null before delivery.
public sealed record TerminationDelivery(BattleTermination Termination, int Attempts = 0,
    OperationStatus? Status = null, Exception? Error = null)
{
    public bool IsConfirmed => Status is OperationStatus.Applied or OperationStatus.Duplicate;
}

// Owned by the local host, outside the lifetime of any individual battle scope.
public sealed class TerminationOutbox
{
    private readonly Dictionary<BattleId, Entry> entries = new();
    private readonly Func<BattleTermination, OperationStatus> terminate;
    private int delivering;

    // IBattleTerminationSink.Submit discards the acknowledgement.
    public TerminationOutbox(MatchmakingService matchmaking)
    {
        ArgumentNullException.ThrowIfNull(matchmaking);
        terminate = matchmaking.Terminate;
    }

    public TerminationOutbox(Func<BattleTermination, OperationStatus> terminate)
    {
        ArgumentNullException.ThrowIfNull(terminate);
        this.terminate = terminate;
    }

    public void Record(BattleTermination termination)
    {
        ArgumentNullException.ThrowIfNull(termination);
        if (termination.BattleId == default || !Enum.IsDefined(termination.Reason))
            throw new ArgumentException("Expected a battle ID and a known end reason.", nameof(termination));

        lock (entries)
        {
            if (entries.TryGetValue(termination.BattleId, out var existing))
            {
                if (existing.Last.Termination != termination)
                    throw new InvalidOperationException("The battle already has a different end reason.");
                return;
            }

            entries.Add(termination.BattleId, new Entry(termination));
        }
    }

    public TerminationDelivery? Get(BattleId id)
    {
        lock (entries)
            return entries.GetValueOrDefault(id)?.Last;
    }

    // One explicit sweep at a time. Records added during delivery wait for the next sweep.
    public void DeliverPending()
    {
        if (Interlocked.Exchange(ref delivering, 1) != 0)
            return;

        try
        {
            Entry[] pending;
            lock (entries)
                pending = entries.Values.Where(entry => !entry.Last.IsConfirmed).ToArray();

            foreach (var entry in pending)
            {
                var previous = entry.Last;
                var attempt = new TerminationDelivery(previous.Termination, previous.Attempts + 1);
                try
                {
                    entry.Last = attempt with { Status = terminate(previous.Termination) };
                }
                catch (Exception error)
                {
                    // The receiver may already have applied the termination. Retry the original.
                    entry.Last = attempt with { Error = error };
                }
            }
        }
        finally
        {
            Volatile.Write(ref delivering, 0);
        }
    }

    private sealed class Entry(BattleTermination termination)
    {
        // Publish the whole outcome without waiting on the registry after a receiver failure.
        internal volatile TerminationDelivery Last = new(termination);
    }
}
