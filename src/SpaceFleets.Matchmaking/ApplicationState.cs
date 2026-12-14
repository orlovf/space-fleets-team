using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public enum ApplicationStatus { Searching, Withdrawn, Reserved, Consumed }

public sealed record ApplicationState(ApplicationSnapshot Snapshot, BotRef Bot, ApplicationStatus Status)
{
    public GroupId? GroupId { get; init; }
}
