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
    internal ImmutableArray<MeteorPath> MeteorPaths { get; private set; } = [];

    internal void Spawn(MeteorSnapshot meteor)
    {
        Meteors = Meteors.Add(new MeteorFlight(meteor));
        Events.Add(new BattleEvent(BattleEventKind.MeteorCreated) { MeteorId = meteor.Id });
    }

    internal void MoveMeteors()
    {
        if (Meteors.IsEmpty)
            return;

        var paths = ImmutableArray.CreateBuilder<MeteorPath>(Meteors.Length);
        var survivors = ImmutableArray.CreateBuilder<MeteorFlight>();
        foreach (var flight in Meteors)
        {
            var path = flight.Advance();
            paths.Add(path);
            if (!path.Exited)
                survivors.Add(flight with { Current = path.End, CompletedTicks = flight.CompletedTicks + 1 });
        }
        MeteorPaths = paths.MoveToImmutable();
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
