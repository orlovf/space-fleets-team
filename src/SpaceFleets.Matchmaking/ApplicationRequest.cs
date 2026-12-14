using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed record ApplicationRequest(
    ApplicationId ApplicationId,
    PlayerId PlayerId,
    BotRef Bot,
    ImmutableArray<RuleProfileKey> AcceptedProfiles);
