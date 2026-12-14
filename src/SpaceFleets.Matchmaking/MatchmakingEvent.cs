using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public enum MatchmakingEventKind { RulesConfirmed, ApplicationSubmitted, ApplicationWithdrawn }

public sealed record MatchmakingEvent(MatchmakingEventKind Kind, ApplicationId ApplicationId, PlayerId PlayerId);
