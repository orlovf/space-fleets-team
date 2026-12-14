using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public enum MatchmakingEventKind
{
    RulesConfirmed, ApplicationSubmitted, ApplicationWithdrawn, ApplicationSearching,
    CandidatesFound, ConfirmationRequested, ParticipationConfirmed, AllParticipantsConfirmed,
    ParticipationDeclined, DissolveGroup, GroupDissolved, CreateBattle, BattleCreated
}

public sealed record MatchmakingEvent(
    MatchmakingEventKind Kind,
    ApplicationId? ApplicationId = null,
    PlayerId? PlayerId = null,
    GroupId? GroupId = null,
    GroupDissolutionReason? Reason = null,
    BattleId? BattleId = null);
