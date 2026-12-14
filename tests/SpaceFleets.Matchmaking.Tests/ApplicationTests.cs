using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.Matchmaking.Tests;

public sealed class ApplicationTests
{
    private static readonly RuleProfileKey Basic = new("basic", 1);
    private static readonly RuleProfileKey Advanced = new("basic", 2);
    private static readonly RuleProfileKey Unknown = new("missing", 1);
    private static readonly RuleProfileCatalog Catalog = RuleProfileCatalog.Create(
        [new RuleProfile(Basic, 2, 1200, []), new RuleProfile(Advanced, 2, 1200, [])]);

    [Fact]
    public void CreatesAnImmutableSearchingSnapshotAndKeepsItForAnEquivalentReplay()
    {
        var clock = new ManualClock();
        var service = new MatchmakingService(clock, Catalog);
        var request = Request(1, 1) with { AcceptedProfiles = [Advanced, Basic, Advanced] };
        var submittedAt = clock.GetUtcNow();

        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(request));
        var application = Assert.IsType<ApplicationState>(service.GetApplication(request.ApplicationId));
        Assert.Equal(request.ApplicationId, application.Snapshot.ApplicationId);
        Assert.Equal(request.PlayerId, application.Snapshot.PlayerId);
        Assert.Equal(submittedAt, application.Snapshot.SubmittedAt);
        Assert.Equal(new[] { Basic, Advanced }, application.Snapshot.AcceptedProfiles);
        Assert.Equal(request.Bot, application.Bot);
        Assert.Equal(ApplicationStatus.Searching, application.Status);
        Assert.Same(application.Snapshot, Assert.Single(service.GetSearchingApplications()));

        clock.Advance();
        Assert.Equal(OperationStatus.Duplicate,
            service.SubmitApplication(request with { AcceptedProfiles = [Basic, Advanced] }));
        Assert.Same(application, service.GetApplication(request.ApplicationId));
        Assert.Equal(new[]
        {
            new MatchmakingEvent(MatchmakingEventKind.RulesConfirmed, request.ApplicationId, request.PlayerId),
            new MatchmakingEvent(MatchmakingEventKind.ApplicationSubmitted, request.ApplicationId, request.PlayerId),
        }, service.GetEvents());
    }

    [Fact]
    public void ReusedIdCannotChangeTheOwnerPinnedBotOrAcceptedProfiles()
    {
        var service = new MatchmakingService(new ManualClock(), Catalog);
        var request = Request(1, 1);
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(request));
        var original = Assert.IsType<ApplicationState>(service.GetApplication(request.ApplicationId));
        var events = service.GetEvents();

        var newerBot = request.Bot with { Version = "v2" };
        Assert.Equal(OperationStatus.Conflict, service.SubmitApplication(request with { Bot = newerBot }));
        Assert.Equal(OperationStatus.Conflict, service.SubmitApplication(request with { PlayerId = Player(2) }));
        Assert.Equal(OperationStatus.Conflict, service.SubmitApplication(request with { AcceptedProfiles = [Advanced] }));
        Assert.Equal(OperationStatus.Duplicate, service.SubmitApplication(request));
        Assert.Same(original, service.GetApplication(request.ApplicationId));
        Assert.Equal("v1", original.Bot.Version);
        Assert.Equal<MatchmakingEvent>(events, service.GetEvents());

        Assert.Equal(OperationStatus.Applied, service.Withdraw(request.ApplicationId, request.PlayerId));
        var fresh = Request(2, 1) with { Bot = newerBot };
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(fresh));
        Assert.Equal(newerBot, service.GetApplication(fresh.ApplicationId)?.Bot);
        Assert.Equal(original.Bot, service.GetApplication(request.ApplicationId)?.Bot);
    }

    [Fact]
    public void WithdrawalRequiresTheOwnerAndLateOperationsDoNotTouchANewApplication()
    {
        var service = new MatchmakingService(new ManualClock(), Catalog);
        var first = Request(1, 1);
        var next = Request(2, 1);
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(first));
        var original = Assert.IsType<ApplicationState>(service.GetApplication(first.ApplicationId));
        var previousSearch = service.GetSearchingApplications();

        Assert.Equal(OperationStatus.NotFound, service.Withdraw(next.ApplicationId, next.PlayerId));
        Assert.Equal(OperationStatus.Forbidden, service.Withdraw(first.ApplicationId, Player(2)));
        Assert.Equal(OperationStatus.Busy, service.SubmitApplication(next));
        Assert.Null(service.GetApplication(next.ApplicationId));
        Assert.Equal(OperationStatus.Applied, service.Withdraw(first.ApplicationId, first.PlayerId));
        Assert.Equal(ApplicationStatus.Searching, original.Status);
        Assert.Same(original.Snapshot, Assert.Single(previousSearch));
        Assert.Empty(service.GetSearchingApplications());
        Assert.Equal(ApplicationStatus.Withdrawn, service.GetApplication(first.ApplicationId)?.Status);
        Assert.Equal(new MatchmakingEvent(MatchmakingEventKind.ApplicationWithdrawn, first.ApplicationId, first.PlayerId),
            service.GetEvents()[2]);
        Assert.Equal(3, service.GetEvents().Length);

        Assert.Equal(OperationStatus.Duplicate, service.Withdraw(first.ApplicationId, first.PlayerId));
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(next));
        var events = service.GetEvents();
        Assert.Equal(OperationStatus.Duplicate, service.Withdraw(first.ApplicationId, first.PlayerId));
        Assert.Equal(OperationStatus.Forbidden, service.Withdraw(first.ApplicationId, Player(2)));
        Assert.Equal(OperationStatus.Duplicate, service.SubmitApplication(first));
        Assert.Equal(OperationStatus.Busy, service.SubmitApplication(Request(3, 1)));
        Assert.Equal(next.ApplicationId, Assert.Single(service.GetSearchingApplications()).ApplicationId);
        Assert.Equal<MatchmakingEvent>(events, service.GetEvents());
    }

    [Fact]
    public void RejectsInvalidInputWithoutCreatingStateOrOccupyingThePlayer()
    {
        var clock = new ManualClock();
        var service = new MatchmakingService(clock, Catalog);
        var valid = Request(1, 1);
        ApplicationRequest[] invalid =
        [
            valid with { ApplicationId = default },
            valid with { PlayerId = default },
            valid with { Bot = null! },
            valid with { Bot = valid.Bot with { BotId = " " } },
            valid with { Bot = valid.Bot with { Version = " " } },
            valid with { AcceptedProfiles = default },
            valid with { AcceptedProfiles = [] },
            valid with { AcceptedProfiles = [Basic, Unknown] },
        ];

        Assert.Throws<ArgumentNullException>(() => new MatchmakingService(null!, Catalog));
        Assert.Throws<ArgumentNullException>(() => new MatchmakingService(clock, null!));
        Assert.Throws<ArgumentNullException>(() => service.SubmitApplication(null!));
        Assert.All(invalid, request => Assert.Equal(OperationStatus.Invalid, service.SubmitApplication(request)));
        Assert.Null(service.GetApplication(valid.ApplicationId));
        Assert.Empty(service.GetSearchingApplications());
        Assert.Empty(service.GetEvents());
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(valid));
        Assert.Equal(OperationStatus.Busy,
            service.SubmitApplication(Request(2, 1) with { AcceptedProfiles = [Unknown] }));
    }

    [Fact]
    public async Task ConcurrentApplicationsForOnePlayerOnlyClaimOneSlot()
    {
        var service = new MatchmakingService(new ManualClock(), Catalog);
        var first = Request(1, 1);
        var second = Request(2, 1);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        async Task<OperationStatus> Submit(ApplicationRequest request)
        {
            await start.Task;
            return service.SubmitApplication(request);
        }

        var firstResult = Submit(first);
        var secondResult = Submit(second);
        start.SetResult();
        var results = await Task.WhenAll(firstResult, secondResult);

        Assert.Single(results, status => status == OperationStatus.Applied);
        Assert.Single(results, status => status == OperationStatus.Busy);
        var applied = results[0] == OperationStatus.Applied ? first : second;
        var rejected = results[0] == OperationStatus.Applied ? second : first;
        Assert.Equal(applied.ApplicationId, Assert.Single(service.GetSearchingApplications()).ApplicationId);
        Assert.Null(service.GetApplication(rejected.ApplicationId));
        Assert.Equal(OperationStatus.Duplicate, service.SubmitApplication(applied));
        Assert.Equal(2, service.GetEvents().Length);
    }

    [Fact]
    public void SelectorReceivesOnlyCurrentSearchingSnapshots()
    {
        var service = new MatchmakingService(new ManualClock(), Catalog);
        var first = Request(1, 1);
        var second = Request(2, 2);
        var third = Request(3, 1);
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(first));
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(second));
        Assert.Equal(OperationStatus.Applied, service.Withdraw(first.ApplicationId, first.PlayerId));
        Assert.Equal(OperationStatus.Applied, service.SubmitApplication(third));

        var selected = MatchSelector.Select(service.GetSearchingApplications(),
            new HashSet<(ApplicationId, ApplicationId)>(), new EmptyHistory(), Catalog);

        Assert.Equal(second.ApplicationId, selected?.First.ApplicationId);
        Assert.Equal(third.ApplicationId, selected?.Second.ApplicationId);
        Assert.Equal(Basic, selected?.Profile.Key);
        Assert.Equal(2, service.GetSearchingApplications().Length);
    }

    private static ApplicationRequest Request(int id, int player) =>
        new(new ApplicationId(Id(id)), Player(player), new BotRef("bot", "v1"), [Basic]);

    private static PlayerId Player(int player) => new(Id(player));
    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;

        public override DateTimeOffset GetUtcNow() => now;

        internal void Advance() => now = now.AddSeconds(1);
    }

    private sealed class EmptyHistory : IMatchHistory
    {
        public int CountCompletedBattles(PlayerId first, PlayerId second) => 0;
    }
}
