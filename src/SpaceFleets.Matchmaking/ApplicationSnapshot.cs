using System;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed record ApplicationSnapshot(
    ApplicationId ApplicationId,
    PlayerId PlayerId,
    ImmutableArray<RuleProfileKey> AcceptedProfiles,
    DateTimeOffset SubmittedAt);
