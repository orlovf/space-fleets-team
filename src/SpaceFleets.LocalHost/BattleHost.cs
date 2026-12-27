using System;
using System.Collections.Generic;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;

namespace SpaceFleets.LocalHost;

// No session or scope is needed to read the outcome or retry its delivery.
public sealed record BattleCompletion(BattleTermination Termination, BattleSnapshot? Snapshot,
    Exception? Failure = null, AggregateException? CleanupError = null)
{
    public BattleResult? Result => Snapshot?.Result;
    public int? LastTick => Snapshot?.Tick;
}

// A single sequential owner drives all transitions, including calls to external code.
public sealed class BattleHost
{
    private readonly BattleInitializer initializer;
    private readonly BattleScopeFactory factory;
    private readonly TerminationOutbox outbox;
    private readonly TimeProvider? clock;
    private readonly Action<BattleSnapshot>? observer;
    private readonly Dictionary<BattleId, LocalBattle> active = new();
    private readonly Dictionary<BattleId, BattleCompletion> completed = new();
    private readonly Dictionary<BattleId, Exception> observerErrors = new();
    private readonly Dictionary<(BattleId, PlayerId), (int Tick, PlayerReceipts Batch)> lastReceipts = new();
    private bool busy;

    public BattleHost(BattleInitializer initializer, BattleScopeFactory factory,
        Func<BattleTermination, OperationStatus> terminate, TimeProvider? timeProvider = null,
        Action<BattleSnapshot>? observer = null)
    {
        ArgumentNullException.ThrowIfNull(initializer);
        ArgumentNullException.ThrowIfNull(factory);
        this.initializer = initializer;
        this.factory = factory;
        outbox = new TerminationOutbox(terminate);
        clock = timeProvider;
        this.observer = observer;
    }

    public BattleCompletion? GetCompletion(BattleId id) => completed.GetValueOrDefault(id);
    public TerminationDelivery? GetDelivery(BattleId id) => outbox.Get(id);
    public Exception? GetObserverError(BattleId id) => observerErrors.GetValueOrDefault(id);
    public BattleSnapshot? GetSnapshot(BattleId id) =>
        active.TryGetValue(id, out var game) ? game.CurrentSnapshot : GetCompletion(id)?.Snapshot;

    // Host-only diagnostics for the latest committed step, including after session cleanup.
    public PlayerReceipts? GetReceipts(BattleId id, int tick, PlayerId sender) =>
        lastReceipts.TryGetValue((id, sender), out var entry) && entry.Tick == tick ? entry.Batch : null;

    public bool PrepareAndStart(BattleId id)
    {
        Enter();
        try
        {
            if (initializer.GetPhase(id) != BattlePhase.Preparing)
                throw new InvalidOperationException("The battle is not awaiting preparation.");

            LocalBattle? game;
            try
            {
                game = LocalBattle.PrepareAndStart(initializer, id, factory, clock);
            }
            catch (Exception error) when (initializer.GetPhase(id) == BattlePhase.PreparationFailed)
            {
                Finish(id, BattleEndReason.InitializationFailed, null, error);
                throw;
            }

            // BattleInit has already rolled back a refused handoff.
            if (game is null)
            {
                Finish(id, BattleEndReason.InitializationFailed, null);
                return false;
            }

            active.Add(id, game);
            return true;
        }
        finally
        {
            busy = false;
        }
    }

    public BattleSnapshot Advance(BattleId id, int expectedTick)
    {
        Enter();
        try
        {
            var previous = GetSnapshot(id);
            if (expectedTick > 0 && previous?.Tick == expectedTick)
                return previous;
            // Caller errors must not terminate a healthy battle.
            if (!active.TryGetValue(id, out var game) || expectedTick != game.CurrentSnapshot.Tick + 1)
                throw new InvalidOperationException("Expected the next tick of an active battle.");

            BattleSnapshot snapshot;
            try
            {
                snapshot = game.Advance(expectedTick);
            }
            catch (Exception error)
            {
                Finish(id, BattleEndReason.SimulationFailed, game, error);
                throw;
            }

            // Use the binding, never the untrusted IDs or target tick of a rejected order.
            foreach (var batch in game.LastReceipts)
                lastReceipts[(id, batch.Sender)] = (snapshot.Tick, batch);

            if (snapshot.Result is { } result)
            {
                var reason = result.Outcome == BattleOutcome.Victory ? BattleEndReason.Victory : BattleEndReason.Draw;
                Finish(id, reason, game);
            }

            try
            {
                observer?.Invoke(snapshot);
            }
            catch (Exception error)
            {
                observerErrors[id] = error;
            }
            return snapshot;
        }
        finally
        {
            busy = false;
        }
    }

    private void Finish(BattleId id, BattleEndReason reason, LocalBattle? game, Exception? failure = null)
    {
        var termination = new BattleTermination(id, reason);
        var completion = new BattleCompletion(termination, game?.CurrentSnapshot, failure);
        active.Remove(id);
        completed.Add(id, completion);
        outbox.Record(termination);

        // Both records are visible before the first bot is disposed. Cleanup cannot change the reason.
        try
        {
            game?.Dispose();
        }
        catch (AggregateException error)
        {
            completed[id] = completion with { CleanupError = error };
        }
        outbox.DeliverPending();
    }

    // Call regularly even when no new players connect. ConnectionCancelled stays with BattleInit.
    public void DeliverPending()
    {
        Enter();
        try
        {
            try
            {
                initializer.Expire();
            }
            finally
            {
                // A failed deadline check must not strand unrelated completed battles.
                outbox.DeliverPending();
            }
        }
        finally
        {
            busy = false;
        }
    }

    private void Enter()
    {
        if (busy)
            throw new InvalidOperationException("Busy");
        busy = true;
    }
}
