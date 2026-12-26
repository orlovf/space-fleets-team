using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public enum BattleOutcome { Victory, Draw }
public enum BattleResultReason { Elimination, MutualDestruction, TickLimit }

public sealed record BattleResult(BattleId BattleId, ImmutableArray<BattleParticipant> Participants,
    RuleProfileKey Profile, int FinalTick, BattleResultReason Reason, FleetId? WinnerFleetId, DateTimeOffset CompletedAt)
{
    public BattleOutcome Outcome => WinnerFleetId.HasValue ? BattleOutcome.Victory : BattleOutcome.Draw;

    public bool Equals(BattleResult? other) =>
        other is not null &&
        BattleId == other.BattleId &&
        Participants.ContentEquals(other.Participants) &&
        Profile == other.Profile &&
        FinalTick == other.FinalTick &&
        Reason == other.Reason &&
        Nullable.Equals(WinnerFleetId, other.WinnerFleetId) &&
        CompletedAt == other.CompletedAt;

    public override int GetHashCode() => HashCode.Combine(BattleId, Participants.GetContentHashCode(),
        Profile, FinalTick, Reason, WinnerFleetId, CompletedAt);
}
