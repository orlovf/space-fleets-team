namespace SpaceFleets.Contracts;

public sealed record BattleParticipant(PlayerId PlayerId, ApplicationId ApplicationId, FleetId FleetId, BotRef Bot);
