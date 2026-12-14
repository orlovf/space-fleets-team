using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed record PlayerParticipation(ApplicationId? ApplicationId, BattleId? BattleId);
