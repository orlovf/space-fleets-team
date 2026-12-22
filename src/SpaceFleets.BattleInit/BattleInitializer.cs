using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public sealed class BattleInitializer : IBattleInitializer
{
    private static readonly TimeSpan ConnectWindow = TimeSpan.FromSeconds(30);
    private readonly Dictionary<BattleId, BattleEntry> battles = new();
    private readonly TimeProvider clock;
    private readonly IBattleTerminationSink terminationSink;
    private readonly object ingress = new();
    private Task tail = Task.CompletedTask;

    private volatile BattleSetupOptions setupOptions;

    public BattleInitializer(TimeProvider clock, IBattleTerminationSink terminationSink,
        BattleSetupOptions? setupOptions = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(terminationSink);
        this.clock = clock;
        this.terminationSink = terminationSink;
        this.setupOptions = setupOptions ?? new BattleSetupOptions();
    }

    // Replacing the host configuration affects only newly accepted battles.
    public BattleSetupOptions SetupOptions
    {
        get => setupOptions;
        set => setupOptions = value ?? throw new ArgumentNullException(nameof(value));
    }

    public BattleCreated? GetBattle(BattleId id)
    {
        lock (battles)
            return battles.GetValueOrDefault(id)?.Created;
    }

    public BattlePhase? GetPhase(BattleId id)
    {
        lock (battles)
            return battles.GetValueOrDefault(id)?.Phase;
    }

    public BattleId Accept(BattleCreated battle)
    {
        ArgumentNullException.ThrowIfNull(battle);
        RejectReentry();
        BattleEntry entry;
        lock (battles)
        {
            // Compare replays first: even a changed deadline conflicts with the original snapshot.
            if (battles.TryGetValue(battle.BattleId, out var registered))
            {
                if (registered.Created != battle)
                    throw new BattleConflictException(battle.BattleId);

                return registered.Created.BattleId;
            }

            Validate(battle);
            entry = new BattleEntry(battle, SetupOptions);
            var expired = entry.TryExpire(clock.GetUtcNow());
            battles.Add(battle.BattleId, entry);
            if (!expired)
                return battle.BattleId;
        }

        SendCancellation(entry);
        return battle.BattleId;
    }

    public ConnectionResult Connect(BattleId id, PlayerId player)
    {
        BattleEntry? cancelled = null;
        var result = Run(now =>
        {
            if (!battles.TryGetValue(id, out var entry))
                return ConnectionResult.NotFound;

            var participants = entry.Created.Participants;
            if (player != participants[0].PlayerId && player != participants[1].PlayerId)
                return ConnectionResult.NotParticipant;

            if (entry.Phase == BattlePhase.Cancelled)
                return ConnectionResult.Cancelled;

            if (entry.TryExpire(now))
            {
                cancelled = entry;
                return ConnectionResult.Cancelled;
            }

            if (!entry.Connected.Add(player))
                return ConnectionResult.Duplicate;

            if (entry.Connected.Count < participants.Length)
                return ConnectionResult.Connected;

            entry.Phase = BattlePhase.Preparing;
            return ConnectionResult.Started;
        });

        if (cancelled is not null)
            SendCancellation(cancelled);
        return result;
    }

    // Alternative to PrepareAndStart for isolated preparation. The caller owns the scope.
    public BattleScope CreateScope(BattleId id, BattleScopeFactory factory, Action<BattleScope>? overrides = null) =>
        CreateScope(id, factory, overrides, out _);

    public bool PrepareAndStart(BattleId id, BattleScopeFactory factory, IBattleStarter starter)
    {
        ArgumentNullException.ThrowIfNull(starter);
        var scope = CreateScope(id, factory, null, out var entry);
        bool accepted;
        try
        {
            var session = new BattleSession(scope, entry.Created, entry.Options);
            accepted = starter.Start(session);
        }
        catch (Exception error)
        {
            entry.Phase = BattlePhase.PreparationFailed;
            scope.Rollback(error);
            throw;
        }

        if (accepted)
        {
            entry.HandOff(scope.Orders);
            return true;
        }

        entry.Phase = BattlePhase.PreparationFailed;
        scope.Dispose();
        return false;
    }

    private BattleScope CreateScope(BattleId id, BattleScopeFactory factory, Action<BattleScope>? overrides,
        out BattleEntry entry)
    {
        ArgumentNullException.ThrowIfNull(factory);
        RejectReentry();
        lock (battles)
        {
            entry = battles[id];
            if (entry.Phase != BattlePhase.Preparing || entry.ScopeClaimed)
                throw new InvalidOperationException("The battle is not awaiting scope creation.");
            entry.ScopeClaimed = true;
        }

        try
        {
            return factory.Create(entry.Created, overrides, entry.Options);
        }
        catch
        {
            entry.Phase = BattlePhase.PreparationFailed;
            throw;
        }
    }

    // Called regularly by the local host, including when no players connect.
    public void Expire()
    {
        var pending = Run(CollectCancellations);
        foreach (var entry in pending)
            SendCancellation(entry);
    }

    private List<BattleEntry> CollectCancellations(DateTimeOffset now)
    {
        List<BattleEntry> cancellations = new();
        foreach (var entry in battles.Values)
        {
            if (entry.RetryCancellation || entry.TryExpire(now))
            {
                // Claim the notification before releasing the lock, including for reentrant sweeps.
                entry.RetryCancellation = false;
                cancellations.Add(entry);
            }
        }
        return cancellations;
    }

    private void RejectReentry()
    {
        if (Monitor.IsEntered(ingress) || Monitor.IsEntered(battles))
            throw new InvalidOperationException("A clock callback cannot start another battle transition.");
    }

    private T Run<T>(Func<DateTimeOffset, T> transition)
    {
        RejectReentry();
        DateTimeOffset receivedAt;
        Task previous;
        var finished = new TaskCompletionSource();
        lock (ingress)
        {
            receivedAt = clock.GetUtcNow();
            previous = tail;
            // An interrupted waiter can finish before its predecessor. Keep both in the chain.
            tail = previous.IsCompleted ? finished.Task : Task.WhenAll(previous, finished.Task);
        }

        try
        {
            previous.GetAwaiter().GetResult();
            lock (battles)
                return transition(receivedAt);
        }
        finally
        {
            // Never wait for another clock read after committing a transition.
            finished.SetResult();
        }
    }

    private void SendCancellation(BattleEntry entry)
    {
        try
        {
            terminationSink.Submit(new BattleTermination(entry.Created.BattleId, BattleEndReason.ConnectionCancelled));
        }
        catch (Exception)
        {
            // Only the sender publishes a retry. Waiting for the registry here could
            // interrupt the sweep and strand the remaining claimed notifications.
            entry.RetryCancellation = true;
        }
    }

    private sealed class BattleEntry(BattleCreated created, BattleSetupOptions options)
    {
        internal BattleCreated Created { get; } = created;
        internal BattleSetupOptions Options { get; } = options;
        // After ScopeClaimed only the preparation owner can complete this entry.
        private volatile BattlePhase phase = BattlePhase.Waiting;
        private volatile OrderGate? handoff;
        internal BattlePhase Phase
        {
            get => handoff?.WasOpened == true ? BattlePhase.HandedOff : phase;
            set => phase = value;
        }
        internal HashSet<PlayerId> Connected { get; } = new();
        internal volatile bool RetryCancellation;
        internal bool ScopeClaimed { get; set; }

        internal void HandOff(OrderGate orders)
        {
            // Publish the gate first: its activation commits both admission and HandedOff.
            handoff = orders;
            if (!orders.TryActivate())
            {
                phase = BattlePhase.PreparationFailed;
                throw new InvalidOperationException("The receiver disposed the session before activation.");
            }
        }

        internal bool TryExpire(DateTimeOffset now)
        {
            if (Phase != BattlePhase.Waiting || now < Created.ConnectDeadline)
                return false;

            Phase = BattlePhase.Cancelled;
            return true;
        }
    }

    internal static void Validate(BattleCreated battle)
    {
        if (battle.BattleId == default || battle.GroupId == default)
            throw new ArgumentException("Battle and group IDs must be nonempty.", nameof(battle));

        if (battle.ConnectDeadline - battle.CreatedAt != ConnectWindow)
            throw new ArgumentException("The connection window must be 30 seconds from creation.", nameof(battle));

        if (!RuleProfile.IsCompleteForV1(battle.SelectedProfile))
            throw new ArgumentException("A complete v1 rule profile is required.", nameof(battle));

        if (battle.Participants.IsDefault || battle.Participants.Length != 2)
            throw new ArgumentException("Exactly two participants are required.", nameof(battle));

        var first = battle.Participants[0];
        var second = battle.Participants[1];
        if (!IsComplete(first) || !IsComplete(second) ||
            first.PlayerId == second.PlayerId || first.ApplicationId == second.ApplicationId || first.FleetId == second.FleetId)
            throw new ArgumentException("Both participants need distinct players, applications and fleets and a pinned bot.", nameof(battle));
    }

    private static bool IsComplete(BattleParticipant? participant) =>
        participant is not null &&
        participant.PlayerId != default &&
        participant.ApplicationId != default &&
        participant.FleetId != default &&
        participant.Bot is not null &&
        !string.IsNullOrWhiteSpace(participant.Bot.BotId) &&
        !string.IsNullOrWhiteSpace(participant.Bot.Version);
}
