using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public enum ApplicationStatus { Searching, Withdrawn }

public sealed record ApplicationState(ApplicationSnapshot Snapshot, BotRef Bot, ApplicationStatus Status);
