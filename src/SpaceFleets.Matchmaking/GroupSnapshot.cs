using System;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public enum GroupStatus { Awaiting, Dissolved, BattleCreated }
public enum GroupDissolutionReason { Declined, Expired, Withdrawn }

public sealed record GroupSnapshot(
    GroupId GroupId,
    ApplicationId FirstApplicationId,
    ApplicationId SecondApplicationId,
    RuleProfile SelectedProfile,
    DateTimeOffset ConfirmationDeadline,
    ImmutableArray<PlayerId> Confirmations,
    GroupStatus Status,
    GroupDissolutionReason? Reason = null)
{
    public BattleId? BattleId { get; init; }
}
