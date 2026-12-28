using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// Only the step owns these copies. Commands see a disposable action adapter, never this draft.
internal sealed class TickDraft(ShipSnapshot[] ships, MotionRun[] runs, TankerSnapshot? tanker = null)
{
    internal TankerSnapshot? Tanker { get; set; } = tanker;
    internal ShipSnapshot[] Ships { get; } = (ShipSnapshot[])ships.Clone();
    internal MotionRun[] Runs { get; } = (MotionRun[])runs.Clone();
    internal List<BattleEvent> Events { get; } = new();
    internal List<RocketFlight> Launches { get; } = new();

    internal ImmutableArray<MeteorFlight> Meteors { get; set; } = [];

    internal void Spawn(MeteorSnapshot meteor)
    {
        Meteors = Meteors.Add(new MeteorFlight(meteor));
        Events.Add(new BattleEvent(BattleEventKind.MeteorCreated) { MeteorId = meteor.Id });
    }

    internal ImmutableArray<MeteorPath>.Builder MoveMeteors()
    {
        var paths = ImmutableArray.CreateBuilder<MeteorPath>(Meteors.Length);
        foreach (var flight in Meteors)
            paths.Add(flight.Advance());
        return paths;
    }

    internal void ApplyMeteorLosses(ImmutableArray<MeteorPath>.Builder paths, IReadOnlyDictionary<MeteorId, double> impacts)
    {
        if (Meteors.IsEmpty)
            return;

        var survivors = ImmutableArray.CreateBuilder<MeteorFlight>();
        for (var index = 0; index < Meteors.Length; index++)
        {
            var flight = Meteors[index];
            var path = paths[index];
            // The clipped endpoint belongs to the flight, even when it exits at time zero.
            if (impacts.TryGetValue(path.Start.Id, out var time))
            {
                var fraction = time >= path.EndFraction ? 1 : time / path.EndFraction;
                var end = path.End with { Y = double.Lerp(path.Start.Y, path.End.Y, fraction) };
                paths[index] = new MeteorPath(path.Start, end, time, Exited: false);
            }
            else if (!path.Exited)
                survivors.Add(flight with { Current = path.End, CompletedTicks = flight.CompletedTicks + 1 });
        }
        Meteors = survivors.ToImmutable();
    }

    private readonly Dictionary<int, (double Speed, int EventIndex)> starts = new();

    internal void RememberStart(int index) => starts.Add(index, (Ships[index].Speed, Events.Count));

    internal void RejectMove(int index, OrderRejectionReason reason)
    {
        var ship = Ships[index];
        if (starts.TryGetValue(index, out var start))
        {
            Ships[index] = ship with { Speed = start.Speed };
            Events[start.EventIndex] = Events[start.EventIndex] with
            {
                Kind = BattleEventKind.OrderRejected,
                Reason = reason
            };
        }
        else
        {
            Events.Add(new BattleEvent(BattleEventKind.MovementRejected, ship.Id, ship.PlayerId, Reason: reason));
        }
    }
}
