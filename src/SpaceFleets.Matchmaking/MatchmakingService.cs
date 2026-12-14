using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed class MatchmakingService
{
    private readonly TimeProvider clock;
    private readonly RuleProfileCatalog profiles;
    private readonly object state = new();
    private readonly Dictionary<ApplicationId, ApplicationState> applications = new();
    private readonly HashSet<PlayerId> activePlayers = new();
    private readonly List<MatchmakingEvent> events = new();

    public MatchmakingService(TimeProvider clock, RuleProfileCatalog profiles)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(profiles);
        this.clock = clock;
        this.profiles = profiles;
    }

    public OperationStatus SubmitApplication(ApplicationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        lock (state)
        {
            var receivedAt = clock.GetUtcNow();
            if (request.ApplicationId.Value == Guid.Empty || request.PlayerId.Value == Guid.Empty ||
                request.Bot is null || string.IsNullOrWhiteSpace(request.Bot.BotId) ||
                string.IsNullOrWhiteSpace(request.Bot.Version) || request.AcceptedProfiles.IsDefaultOrEmpty)
                return OperationStatus.Invalid;

            var accepted = request.AcceptedProfiles.Distinct().Order(RuleProfileCatalog.ProfileOrder).ToImmutableArray();
            if (applications.TryGetValue(request.ApplicationId, out var previous))
            {
                return previous.Snapshot.PlayerId == request.PlayerId && previous.Bot == request.Bot &&
                    previous.Snapshot.AcceptedProfiles.SequenceEqual(accepted)
                    ? OperationStatus.Duplicate
                    : OperationStatus.Conflict;
            }

            if (activePlayers.Contains(request.PlayerId))
                return OperationStatus.Busy;
            if (!profiles.AreAcceptedProfilesValid(accepted))
                return OperationStatus.Invalid;

            var snapshot = new ApplicationSnapshot(request.ApplicationId, request.PlayerId, accepted, receivedAt);
            applications.Add(request.ApplicationId, new ApplicationState(snapshot, request.Bot, ApplicationStatus.Searching));
            activePlayers.Add(request.PlayerId);
            events.Add(new MatchmakingEvent(MatchmakingEventKind.RulesConfirmed, request.ApplicationId, request.PlayerId));
            events.Add(new MatchmakingEvent(MatchmakingEventKind.ApplicationSubmitted, request.ApplicationId, request.PlayerId));
            return OperationStatus.Applied;
        }
    }

    public OperationStatus Withdraw(ApplicationId applicationId, PlayerId playerId)
    {
        lock (state)
        {
            if (!applications.TryGetValue(applicationId, out var application))
                return OperationStatus.NotFound;
            if (application.Snapshot.PlayerId != playerId)
                return OperationStatus.Forbidden;
            if (application.Status == ApplicationStatus.Withdrawn)
                return OperationStatus.Duplicate;

            applications[applicationId] = application with { Status = ApplicationStatus.Withdrawn };
            activePlayers.Remove(playerId);
            events.Add(new MatchmakingEvent(MatchmakingEventKind.ApplicationWithdrawn, applicationId, playerId));
            return OperationStatus.Applied;
        }
    }

    public ApplicationState? GetApplication(ApplicationId id)
    {
        lock (state)
            return applications.GetValueOrDefault(id);
    }

    public ImmutableArray<ApplicationSnapshot> GetSearchingApplications()
    {
        lock (state)
        {
            return applications.Values.Where(application => application.Status == ApplicationStatus.Searching)
                .Select(application => application.Snapshot)
                .ToImmutableArray();
        }
    }

    public ImmutableArray<MatchmakingEvent> GetEvents()
    {
        lock (state)
            return events.ToImmutableArray();
    }
}
