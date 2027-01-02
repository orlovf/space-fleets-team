using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.LocalHost;

[Flags]
public enum TraceIssues
{
    None = 0,
    Gap = 1,
    Late = 2,
    Conflict = 4,
    AfterFinal = 8,
    Invalid = 16
}

public sealed record BattleTrace(ImmutableList<BattleSnapshot> Snapshots, TraceIssues Issues)
{
    public BattleSnapshot? Initial => Snapshots.FirstOrDefault() is { Tick: 0 } start ? start : null;
    public BattleSnapshot? Last => Snapshots.LastOrDefault();
    public BattleSnapshot? Final => Last is { Result: not null } end ? end : null;

    internal BattleTrace Append(BattleSnapshot snapshot)
    {
        var tick = snapshot.Tick;
        var valid = snapshot.Result is { } result
            ? tick is >= 1 and <= 1200 && result.BattleId == snapshot.BattleId && result.FinalTick == tick
            : tick is >= 0 and < 1200;
        if (!valid)
            return this with { Issues = Issues | TraceIssues.Invalid };

        var last = Last;
        var next = (last?.Tick ?? -1) + 1;
        if (tick < next)
        {
            // Search by tick only on replay. Gaps make list indices unreliable.
            var original = Snapshots.Find(frame => frame.Tick == tick);
            if (original == snapshot)
                return this;

            return this with { Issues = Issues | (original is null ? TraceIssues.Late : TraceIssues.Conflict) };
        }

        if (last?.Result is not null)
            return this with { Issues = Issues | TraceIssues.AfterFinal };

        return new BattleTrace(Snapshots.Add(snapshot), tick == next ? Issues : Issues | TraceIssues.Gap);
    }
}

// One sequential owner, like BattleHost. Previously returned traces remain immutable.
public sealed class BattleObserver
{
    private static readonly BattleTrace Empty = new(ImmutableList<BattleSnapshot>.Empty, TraceIssues.None);
    private readonly Dictionary<BattleId, BattleTrace> traces = new();

    public BattleTrace GetTrace(BattleId id) => traces.GetValueOrDefault(id, Empty);

    public void OnSnapshot(BattleSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        var id = snapshot.BattleId;
        if (id == default)
            throw new ArgumentException("A battle ID is required.", nameof(snapshot));

        traces[id] = GetTrace(id).Append(snapshot);
    }
}
