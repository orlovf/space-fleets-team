using System;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

public sealed class BattleState
{
    internal const double TickSeconds = 0.1;
    private readonly BattleRules rules;
    private readonly bool executable;
    private readonly TimeProvider clock;
    private readonly Action<BattleResult>? onCompleted;
    private ImmutableArray<RocketFlight> flights = [];
    private ImmutableArray<MeteorFlight> meteors = [];
    private MotionRun[] runs;
    internal bool Advancing { get; private set; }

    public static BattleState ForReplay(BattleReady ready, TimeProvider? timeProvider = null,
        Action<BattleResult>? onCompleted = null)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(ready.Battle);
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands());
        return FromRules(ready, rules, timeProvider, onCompleted);
    }

    public static BattleState FromRules(BattleReady ready, BattleRules rules, TimeProvider? timeProvider = null,
        Action<BattleResult>? onCompleted = null)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var state = new BattleState(ready, rules, timeProvider, onCompleted);
        state.RequireExecutable();
        return state;
    }

    // Unbound command overrides are only sufficient for the base profile.
    public BattleState(BattleReady ready, MotionCommands? commands = null,
        TimeProvider? timeProvider = null, Action<BattleResult>? onCompleted = null)
        : this(ready, BattleRules.Build(MotionCommands.BasicProfile, commands ?? new MotionCommands()),
            timeProvider, onCompleted)
    { }

    private BattleState(BattleReady ready, BattleRules rules, TimeProvider? timeProvider, Action<BattleResult>? onCompleted)
    {
        ArgumentNullException.ThrowIfNull(ready);
        ArgumentNullException.ThrowIfNull(ready.Battle);
        ArgumentNullException.ThrowIfNull(ready.Settings);
        if (!RuleProfile.IsCompleteForV1(ready.Battle.SelectedProfile))
            throw new ArgumentException("Expected a complete version 1 battle profile.", nameof(ready));
        ValidateRoster(ready);

        Ready = ready;
        this.rules = rules;
        executable = rules.Matches(ready);
        clock = timeProvider ?? TimeProvider.System;
        this.onCompleted = onCompleted;
        InitialSnapshot = new BattleSnapshot(ready.Battle.BattleId, ready.InitialTick, ready.Ships)
        {
            Tanker = ready.Tanker
        };
        CurrentSnapshot = InitialSnapshot;
        // All elements are immutable. Replacing a ship affects only this battle's working array.
        Ships = ready.Ships.AsSpan().ToArray();
        runs = new MotionRun[Ships.Length];
        Orders = new OrderInbox(this, refuelEnabled: ready.Tanker is not null);
    }

    public BattleReady Ready { get; }
    public BattleSnapshot InitialSnapshot { get; }
    public BattleSnapshot CurrentSnapshot { get; private set; }
    public BattleResult? Result => CurrentSnapshot.Result;
    public OrderInbox Orders { get; }
    internal ShipSnapshot[] Ships { get; private set; }

    internal void RequireExecutable()
    {
        if (!executable)
            throw new NotSupportedException($"Battle rules do not match the starting world for '{Ready.Battle.SelectedProfile.Key}'.");
    }

    public BattleSnapshot Advance(int expectedTick)
    {
        if (Advancing)
            throw new InvalidOperationException("Busy");
        if (expectedTick > 0 && expectedTick == CurrentSnapshot.Tick)
            return CurrentSnapshot;
        if (Result is not null)
            throw new InvalidOperationException("Battle has finished.");
        if (expectedTick != CurrentSnapshot.Tick + 1)
            throw new InvalidOperationException("Expected the next simulation tick.");

        var batch = Orders.TakeForStep(expectedTick);
        Advancing = true;
        try
        {
            Commit(batch);
            // A consumer failure cannot roll back the committed tick or cause a second notification.
            if (Result is { } result)
                onCompleted?.Invoke(result);
            return CurrentSnapshot;
        }
        finally
        {
            Advancing = false;
        }
    }

    private void Commit(TickOrders batch)
    {
        try
        {
            var draft = new TickDraft(Ships, runs, CurrentSnapshot.Tanker) { Meteors = meteors };
            var (snapshot, nextFlights) = new MotionStep(Ready, rules, draft).Execute(batch, flights, clock);
            if (snapshot.Result is not null)
                Orders.Seal();
            Ships = draft.Ships;
            runs = draft.Runs;
            flights = nextFlights;
            meteors = draft.Meteors;
            CurrentSnapshot = snapshot;
        }
        catch
        {
            // A technical failure ends intake. Never replay partially executed commands.
            Orders.Seal();
            throw;
        }
    }

    private static void ValidateRoster(BattleReady ready)
    {
        var sides = ready.Battle.Participants;
        var count = ready.Settings.ShipsPerFleet;
        if (ready.Battle.BattleId == default || sides.AsSpan().Length != 2 ||
            count <= 0 || ready.Ships.AsSpan().Length != 2L * count)
            throw new ArgumentException("Expected a battle with two complete fleets.", nameof(ready));

        var first = sides[0];
        var second = sides[1];
        if (first is null || second is null || first.PlayerId == second.PlayerId || first.FleetId == second.FleetId)
            throw new ArgumentException("Expected distinct players and fleets.", nameof(ready));

        for (var index = 0; index < ready.Ships.Length; index++)
        {
            var owner = sides[index / count];
            var ship = ready.Ships[index];
            if (ship is null || owner.PlayerId == default || owner.FleetId == default ||
                ship.PlayerId != owner.PlayerId || ship.Id != new ShipId(owner.FleetId, index % count + 1))
                throw new ArgumentException("Ship identity or order does not match the roster.", nameof(ready));
        }
    }
}
