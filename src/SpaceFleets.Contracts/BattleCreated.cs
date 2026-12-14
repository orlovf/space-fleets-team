using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public sealed record BattleCreated(
    BattleId BattleId,
    GroupId GroupId,
    DateTimeOffset CreatedAt,
    DateTimeOffset ConnectDeadline,
    ImmutableArray<BattleParticipant> Participants,
    RuleProfile SelectedProfile)
{
    public bool Equals(BattleCreated? other) =>
        other is not null &&
        BattleId == other.BattleId &&
        GroupId == other.GroupId &&
        CreatedAt == other.CreatedAt &&
        ConnectDeadline == other.ConnectDeadline &&
        Participants.ContentEquals(other.Participants) &&
        SelectedProfile == other.SelectedProfile;

    public override int GetHashCode() =>
        HashCode.Combine(BattleId, GroupId, CreatedAt, ConnectDeadline, Participants.GetContentHashCode(), SelectedProfile);
}
