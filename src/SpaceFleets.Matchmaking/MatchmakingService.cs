using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed partial class MatchmakingService : IParticipationConfirmationSink, IBattleTerminationSink
{
    private static readonly TimeSpan ConfirmationWindow = TimeSpan.FromSeconds(30);

    private readonly TimeProvider clock;
    private readonly RuleProfileCatalog profiles;
    private readonly Func<Guid> newGroupId;
    private readonly object ingress = new();
    private readonly object state = new();
    private readonly Dictionary<ApplicationId, ApplicationState> applications = new();
    private readonly Dictionary<PlayerId, PlayerParticipation> participation = new();
    private readonly Dictionary<GroupId, GroupSnapshot> groups = new();
    private readonly Dictionary<GroupId, PlayerId> declinedBy = new();
    private readonly HashSet<(ApplicationId First, ApplicationId Second)> excludedPairs = new();
    private readonly List<MatchmakingEvent> events = new();
    private Task tail = Task.CompletedTask;

    public MatchmakingService(
        TimeProvider clock, RuleProfileCatalog profiles, Func<Guid>? newGroupId = null, Func<Guid>? newBattleEntityId = null)
    {
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(profiles);
        this.clock = clock;
        this.profiles = profiles;
        this.newGroupId = newGroupId ?? Guid.NewGuid;
        this.newBattleEntityId = newBattleEntityId ?? Guid.NewGuid;
    }

    public OperationStatus SubmitApplication(ApplicationRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Run(receivedAt =>
        {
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

            if (participation.ContainsKey(request.PlayerId))
                return OperationStatus.Busy;
            if (!profiles.AreAcceptedProfilesValid(accepted))
                return OperationStatus.Invalid;

            var snapshot = new ApplicationSnapshot(request.ApplicationId, request.PlayerId, accepted, receivedAt);
            applications.Add(request.ApplicationId, new ApplicationState(snapshot, request.Bot, ApplicationStatus.Searching));
            participation.Add(request.PlayerId, new PlayerParticipation(request.ApplicationId, null));
            events.Add(new MatchmakingEvent(MatchmakingEventKind.RulesConfirmed, request.ApplicationId, request.PlayerId));
            events.Add(new MatchmakingEvent(MatchmakingEventKind.ApplicationSubmitted, request.ApplicationId, request.PlayerId));
            return OperationStatus.Applied;
        });
    }

    public GroupSnapshot? TryMatch(IMatchHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return Run<GroupSnapshot?>(_ =>
        {
            var searching = GetSearchingApplications();
            if (MatchSelector.Select(searching, excludedPairs, history, profiles) is not { } proposal)
            {
                foreach (var application in searching.OrderBy(item => item.SubmittedAt)
                             .ThenBy(item => item.ApplicationId.Value))
                    events.Add(new MatchmakingEvent(MatchmakingEventKind.ApplicationSearching,
                        application.ApplicationId, application.PlayerId));
                return null;
            }

            var groupId = new GroupId(newGroupId());
            if (groupId.Value == Guid.Empty)
                throw new InvalidOperationException("Generated group IDs must be nonempty.");
            if (groups.ContainsKey(groupId))
                throw new InvalidOperationException("The generated group ID is already in use.");

            var group = new GroupSnapshot(groupId, proposal.First.ApplicationId, proposal.Second.ApplicationId,
                proposal.Profile, clock.GetUtcNow() + ConfirmationWindow, [], GroupStatus.Awaiting);

            groups.Add(groupId, group);
            Reserve(proposal.First, groupId);
            Reserve(proposal.Second, groupId);
            events.Add(new MatchmakingEvent(MatchmakingEventKind.CandidatesFound, GroupId: groupId));
            events.Add(new MatchmakingEvent(MatchmakingEventKind.ConfirmationRequested,
                proposal.First.ApplicationId, proposal.First.PlayerId, groupId));
            events.Add(new MatchmakingEvent(MatchmakingEventKind.ConfirmationRequested,
                proposal.Second.ApplicationId, proposal.Second.PlayerId, groupId));
            return group;
        });
    }

    public void Submit(ParticipationConfirmation confirmation) => Confirm(confirmation);

    public OperationStatus Confirm(ParticipationConfirmation confirmation) => Run(receivedAt =>
    {
        ArgumentNullException.ThrowIfNull(confirmation);
        var check = FindGroupForPlayer(confirmation.GroupId, confirmation.PlayerId, out var group);
        if (group is null)
            return check;

        if (group.Status != GroupStatus.Awaiting)
            return group.Confirmations.Contains(confirmation.PlayerId) ? OperationStatus.Duplicate : OperationStatus.Stale;

        if (receivedAt >= group.ConfirmationDeadline)
        {
            Dissolve(group, GroupDissolutionReason.Expired);
            return OperationStatus.Expired;
        }

        if (group.Confirmations.Contains(confirmation.PlayerId))
            return OperationStatus.Duplicate;

        var confirmations = group.Confirmations.Add(confirmation.PlayerId);
        if (confirmations.Length == 2)
            CreateBattle(group, confirmations, confirmation.PlayerId);
        else
        {
            groups[group.GroupId] = group with { Confirmations = confirmations };
            events.Add(new MatchmakingEvent(MatchmakingEventKind.ParticipationConfirmed,
                PlayerId: confirmation.PlayerId, GroupId: group.GroupId));
        }
        return OperationStatus.Applied;
    });

    public OperationStatus Decline(GroupId groupId, PlayerId playerId) => Run(receivedAt =>
    {
        var check = FindGroupForPlayer(groupId, playerId, out var group);
        if (group is null)
            return check;

        if (group.Status != GroupStatus.Awaiting)
            return group.Reason == GroupDissolutionReason.Declined && declinedBy[groupId] == playerId
                ? OperationStatus.Duplicate
                : OperationStatus.Stale;

        if (receivedAt >= group.ConfirmationDeadline)
        {
            Dissolve(group, GroupDissolutionReason.Expired);
            return OperationStatus.Expired;
        }

        declinedBy.Add(groupId, playerId);
        events.Add(new MatchmakingEvent(MatchmakingEventKind.ParticipationDeclined,
            PlayerId: playerId, GroupId: groupId));
        Dissolve(group, GroupDissolutionReason.Declined);
        return OperationStatus.Applied;
    });

    public OperationStatus Expire(GroupId groupId) => Run(receivedAt =>
    {
        if (!groups.TryGetValue(groupId, out var group))
            return OperationStatus.NotFound;
        if (group.Status != GroupStatus.Awaiting)
            return group.Reason == GroupDissolutionReason.Expired ? OperationStatus.Duplicate : OperationStatus.Stale;
        if (receivedAt < group.ConfirmationDeadline)
            return OperationStatus.TooEarly;

        Dissolve(group, GroupDissolutionReason.Expired);
        return OperationStatus.Applied;
    });

    public OperationStatus Withdraw(ApplicationId applicationId, PlayerId playerId) => Run(_ =>
    {
        if (!applications.TryGetValue(applicationId, out var application))
            return OperationStatus.NotFound;
        if (application.Snapshot.PlayerId != playerId)
            return OperationStatus.Forbidden;
        if (application.Status == ApplicationStatus.Withdrawn)
            return OperationStatus.Duplicate;
        if (application.Status == ApplicationStatus.Consumed)
            return OperationStatus.Stale;

        if (application.GroupId is { } groupId)
        {
            WithdrawApplication(application);
            Dissolve(groups[groupId], GroupDissolutionReason.Withdrawn, applicationId);
        }
        else
            WithdrawApplication(application);

        return OperationStatus.Applied;
    });

    public GroupSnapshot? GetGroup(GroupId id)
    {
        lock (state)
            return groups.GetValueOrDefault(id);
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

    private void Reserve(ApplicationSnapshot snapshot, GroupId groupId)
    {
        applications[snapshot.ApplicationId] = applications[snapshot.ApplicationId] with
        {
            Status = ApplicationStatus.Reserved,
            GroupId = groupId
        };
    }

    private void WithdrawApplication(ApplicationState application)
    {
        var snapshot = application.Snapshot;
        applications[snapshot.ApplicationId] = application with { Status = ApplicationStatus.Withdrawn, GroupId = null };
        participation.Remove(snapshot.PlayerId);
        events.Add(new MatchmakingEvent(MatchmakingEventKind.ApplicationWithdrawn, snapshot.ApplicationId, snapshot.PlayerId));
    }

    private void Dissolve(GroupSnapshot group, GroupDissolutionReason reason, ApplicationId? withdrawn = null)
    {
        if (withdrawn is null)
            excludedPairs.Add((group.FirstApplicationId, group.SecondApplicationId));

        foreach (var applicationId in new[] { group.FirstApplicationId, group.SecondApplicationId })
        {
            if (applicationId != withdrawn)
                applications[applicationId] = applications[applicationId] with
                {
                    Status = ApplicationStatus.Searching,
                    GroupId = null
                };
        }

        groups[group.GroupId] = group with { Status = GroupStatus.Dissolved, Reason = reason };
        events.Add(new MatchmakingEvent(MatchmakingEventKind.DissolveGroup, GroupId: group.GroupId, Reason: reason));
        events.Add(new MatchmakingEvent(MatchmakingEventKind.GroupDissolved, GroupId: group.GroupId, Reason: reason));
    }

    private OperationStatus FindGroupForPlayer(GroupId groupId, PlayerId playerId, out GroupSnapshot? group)
    {
        if (!groups.TryGetValue(groupId, out group))
            return OperationStatus.NotFound;
        if (applications[group.FirstApplicationId].Snapshot.PlayerId == playerId ||
            applications[group.SecondApplicationId].Snapshot.PlayerId == playerId)
            return OperationStatus.Applied;

        group = null;
        return OperationStatus.Forbidden;
    }

    private T Run<T>(Func<DateTimeOffset, T> transition)
    {
        if (Monitor.IsEntered(state))
            throw new InvalidOperationException("A state transition cannot call another transition.");

        DateTimeOffset receivedAt;
        Task previous;
        var finished = new TaskCompletionSource();
        lock (ingress)
        {
            receivedAt = clock.GetUtcNow();
            previous = tail;
            // An interrupted waiter may finish early. Its successors must still wait for its predecessor.
            tail = previous.IsCompleted ? finished.Task : Task.WhenAll(previous, finished.Task);
        }

        try
        {
            previous.GetAwaiter().GetResult();
            lock (state)
                return transition(receivedAt);
        }
        finally
        {
            finished.SetResult();
        }
    }
}
