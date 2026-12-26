using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal static class TickOutcome
{
    // Evaluate the final roster only once, after all contact groups have been resolved.
    internal static BattleResult? Evaluate(BattleCreated battle, int tick, ShipSnapshot[] ships,
        List<BattleEvent> events, TimeProvider clock)
    {
        var first = battle.Participants[0].FleetId;
        var second = battle.Participants[1].FleetId;
        var firstAlive = false;
        var secondAlive = false;
        foreach (var ship in ships)
        {
            if (!ship.IsActive)
                continue;
            if (ship.Id.FleetId == first)
                firstAlive = true;
            else
                secondAlive = true;
        }

        FleetId? winner = null;
        BattleResultReason reason;
        if (firstAlive != secondAlive)
        {
            winner = firstAlive ? first : second;
            reason = BattleResultReason.Elimination;
        }
        else if (!firstAlive)
            reason = BattleResultReason.MutualDestruction;
        else if (tick == battle.SelectedProfile.MaxTicks)
            reason = BattleResultReason.TickLimit;
        else
        {
            events.Add(new BattleEvent(BattleEventKind.BattleContinues));
            return null;
        }

        var result = new BattleResult(battle.BattleId, battle.Participants, battle.SelectedProfile.Key,
            tick, reason, winner, clock.GetUtcNow());
        events.Add(new BattleEvent(winner.HasValue ? BattleEventKind.WinnerDetermined : BattleEventKind.Draw)
        {
            WinnerFleetId = winner,
            ResultReason = reason
        });
        events.Add(new BattleEvent(BattleEventKind.BattleEnded));
        return result;
    }
}
