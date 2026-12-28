using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.Integration.Tests;

// Closed-form expectations for the two pilots on the 1000 x 600 field.
internal static class RuleMatrixExpected
{
    private static Guid OrderId(int tick, int slot = 1) => new(tick * 10 + slot, 0, 0, new byte[8]);

    internal static BattleSnapshot Frame(BattleResult result, int tick, bool fuel, bool missiles, bool meteors, bool refuel)
    {
        var left = result.Participants[0];
        var right = result.Participants[1];
        var final = tick == result.FinalTick;
        var moved = fuel && !refuel ? Math.Min(tick, 100) : tick;
        var refueled = refuel && tick >= 51;
        var mover = new ShipSnapshot(new ShipId(left.FleetId, 1), left.PlayerId, 150 + 5 * moved, 300,
            0, tick == 0 ? 0 : 50, 20, true, fuel ? (refueled ? 130 : 100) - moved : null)
        { Missiles = missiles ? tick < 127 ? 10 : 9 : null };
        var target = new ShipSnapshot(new ShipId(right.FleetId, 1), right.PlayerId, 850, 300,
            tick == 0 ? 180 : 0, 0, 20, !final, fuel ? 100 : null)
        { Missiles = missiles ? Math.Max(0, 10 - tick) : null };
        var frame = new BattleSnapshot(result.BattleId, tick, [mover, target])
        {
            Tanker = refuel ? new TankerSnapshot(500, 300, refueled ? 270 : 300) : null
        };
        if (tick == 0)
            return frame;

        var events = new List<BattleEvent>();
        if (tick == 1)
        {
            events.Add(new(BattleEventKind.ShipTurned, target.Id, right.PlayerId, OrderId(1)));
            events.Add(new(BattleEventKind.MovementStarted, mover.Id, left.PlayerId, OrderId(1)));
        }
        if (tick <= 11)
        {
            var id = OrderId(tick, tick == 1 ? 2 : 1);
            events.Add(missiles && tick == 11
                ? new(BattleEventKind.OrderRejected, target.Id, right.PlayerId, id, OrderRejectionReason.NoMissiles)
                : new(BattleEventKind.ShipFired, target.Id, right.PlayerId, id));
        }
        if (tick == 51)
            events.Add(refuel
                ? new(BattleEventKind.ShipRefueled, mover.Id, left.PlayerId, OrderId(51)) { FuelTransferred = 30 }
                : new(BattleEventKind.OrderRejected, mover.Id, left.PlayerId, OrderId(51), OrderRejectionReason.UnsupportedAction));
        if (tick == 127)
            events.Add(new(BattleEventKind.ShipFired, mover.Id, left.PlayerId, OrderId(127)));
        if (moved < tick)
            events.Add(new(BattleEventKind.MovementRejected, mover.Id, left.PlayerId,
                Reason: OrderRejectionReason.InsufficientFuel));

        var paths = OutgoingShots(result.BattleId, target, tick, missiles);
        if (tick >= 127)
        {
            // Launch inherits the position after 100 or 126 elapsed steps. In double
            // 126 * 0.1 seconds puts the origin one ULP beyond the ideal X=780.
            var elapsed = (fuel && !refuel ? 100 : 126) * 0.1;
            var x = 150 + 50 * elapsed + 25 * (tick - 127);
            paths = [WinningShot(result.BattleId, mover, OrderId(127), x, final)];
        }
        frame = frame with
        {
            RocketPaths = paths,
            Rockets = [.. paths.Where(p => !p.Exited && !final).Select(p => p.End)]
        };
        if (meteors && tick >= 100)
            frame = Wave(frame, events, final);

        FinishEvents(events, target.Id, final ? result : null, frame);
        return frame with { Events = [.. events], Result = final ? result : null };
    }

    private static ImmutableArray<RocketPath> OutgoingShots(BattleId battle, ShipSnapshot ship, int tick, bool missiles)
    {
        var paths = ImmutableArray.CreateBuilder<RocketPath>();
        // Six steps take a rocket to X=1000. The next step records a zero-length exit.
        for (var fired = Math.Max(1, tick - 6); fired <= Math.Min(tick, missiles ? 10 : 11); fired++)
        {
            var id = new RocketId(battle, ship.PlayerId, OrderId(fired, fired == 1 ? 2 : 1));
            var x = 850 + 25 * (tick - fired);
            var start = new RocketSnapshot(id, ship.Id, x, 300, 0, 250, 2);
            paths.Add(x == 1000 ? new(start, start, 0, true)
                : new(start, start with { X = x + 25 }, 1, false));
        }
        return paths.ToImmutable();
    }

    private static BattleSnapshot Wave(BattleSnapshot frame, List<BattleEvent> events, bool final)
    {
        var y = 600 - 10 * (frame.Tick - 100);
        var left = new MeteorSnapshot(new MeteorId(frame.BattleId, 1, 0), 150, y, 270, 100, 10);
        var right = new MeteorSnapshot(new MeteorId(frame.BattleId, 1, 1), 850, y, 270, 100, 10);
        if (frame.Tick == 100)
        {
            events.Add(new(BattleEventKind.MeteorCreated) { MeteorId = left.Id });
            events.Add(new(BattleEventKind.MeteorCreated) { MeteorId = right.Id });
        }
        var a = new MeteorPath(left, left with { Y = y - 10 }, 1, false);
        var b = new MeteorPath(right, right with { Y = y - 10 }, 1, false);
        return frame with { MeteorPaths = [a, b], Meteors = final ? [a.End] : [a.End, b.End] };
    }

    internal static RocketPath WinningShot(BattleId battle, ShipSnapshot ship, Guid orderId, double x, bool final)
    {
        var start = new RocketSnapshot(new RocketId(battle, ship.PlayerId, orderId), ship.Id, x, 300, 0, 250, 2);
        // Time to the target centre minus the time to cross the combined radii.
        var fraction = final ? (850 - x) / 25 - 22 / 25d : 1;
        return new(start, start with { X = final ? 828 : x + 25 }, fraction, false);
    }

    internal static void FinishEvents(List<BattleEvent> events, ShipId target, BattleResult? result, BattleSnapshot frame)
    {
        events.Add(new(BattleEventKind.ObjectsMoved));
        if (result is null)
        {
            events.Add(new(BattleEventKind.BattleContinues));
            return;
        }

        var impact = frame.MeteorPaths.IsEmpty
            ? new BattleEvent(BattleEventKind.ObjectsDestroyed)
            {
                Cause = DestructionCause.RocketImpact,
                ContactFraction = frame.RocketPaths[0].EndFraction,
                RocketId = frame.RocketPaths[0].Start.Id
            }
            : new BattleEvent(BattleEventKind.ObjectsDestroyed)
            {
                Cause = DestructionCause.MeteorImpact,
                ContactFraction = 1,
                MeteorId = frame.MeteorPaths[1].Start.Id
            };
        events.Add(impact);
        events.Add(impact with { ShipId = target, RocketId = null, MeteorId = null });
        events.Add(new(BattleEventKind.WinnerDetermined)
        {
            WinnerFleetId = result.WinnerFleetId,
            ResultReason = result.Reason
        });
        events.Add(new(BattleEventKind.BattleEnded));
    }
}
