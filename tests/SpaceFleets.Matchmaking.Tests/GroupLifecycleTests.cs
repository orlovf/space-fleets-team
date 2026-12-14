using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.Matchmaking.Tests;

public sealed class GroupLifecycleTests
{
    [Fact]
    public void ReservesAnExclusivePairAndKeepsTheCreatedBattleOnReplay()
    {
        var fixture = new Fixture();
        fixture.Submit(1, 1, Other.Key, Basic.Key);
        fixture.Submit(2, 2, Other.Key, Basic.Key);
        var group = fixture.Match();
        Assert.NotEqual(default, group.GroupId.Value);
        Assert.Equal(fixture.Clock.GetUtcNow().AddSeconds(30), group.ConfirmationDeadline);
        Assert.Equal(Basic, group.SelectedProfile);
        Assert.Collection(fixture.Service.GetEvents().Skip(4),
            found =>
            {
                Assert.Equal(MatchmakingEventKind.CandidatesFound, found.Kind);
                Assert.Equal(group.GroupId, found.GroupId);
                Assert.Null(found.ApplicationId);
                Assert.Null(found.PlayerId);
            },
            first => AssertConfirmationRequested(first, group, 1),
            second => AssertConfirmationRequested(second, group, 2));
        Assert.Equal(group.GroupId, fixture.ApplicationState(1).GroupId);
        Assert.Equal(group.GroupId, fixture.ApplicationState(2).GroupId);
        Assert.Empty(fixture.Service.GetSearchingApplications());
        Assert.Null(fixture.Service.TryMatch(fixture.History));
        Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(3, 1)));

        IParticipationConfirmationSink sink = fixture.Service;
        sink.Submit(new ParticipationConfirmation(group.GroupId, Player(1)));
        Assert.Equal(OperationStatus.Duplicate, fixture.Confirm(group, 1));
        Assert.Equal(Player(1), Assert.Single(fixture.Group(group).Confirmations));
        fixture.Clock.Advance(29_999);
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(group, 2));
        var confirmed = fixture.Group(group);
        Assert.Equal(GroupStatus.BattleCreated, confirmed.Status);
        Assert.Equal(group.ConfirmationDeadline, confirmed.ConfirmationDeadline);
        Assert.Equal(new[] { Player(1), Player(2) }, confirmed.Confirmations);

        int eventCount = fixture.Service.GetEvents().Length;
        fixture.Clock.Advance(2);
        Assert.Equal(OperationStatus.Duplicate, fixture.Confirm(group, 2));
        Assert.Equal(OperationStatus.Stale, fixture.Service.Expire(group.GroupId));
        Assert.Equal(OperationStatus.Stale, fixture.Decline(group, 2));
        Assert.Equal(OperationStatus.Stale, fixture.Withdraw(1, 1));
        Assert.Equal(OperationStatus.Stale, fixture.Withdraw(2, 2));
        Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(3, 1)));
        Assert.Same(confirmed, fixture.Group(group));
        Assert.Equal(ApplicationStatus.Consumed, fixture.ApplicationState(1).Status);
        Assert.Equal(ApplicationStatus.Consumed, fixture.ApplicationState(2).Status);
        Assert.Equal(eventCount, fixture.Service.GetEvents().Length);
        Assert.Equal(2, fixture.EventCount(MatchmakingEventKind.ParticipationConfirmed));
        Assert.Equal(1, fixture.EventCount(MatchmakingEventKind.AllParticipantsConfirmed));
    }

    [Theory]
    [InlineData(29_999, false)]
    [InlineData(29_999, true)]
    [InlineData(30_000, false)]
    [InlineData(30_000, true)]
    [InlineData(30_001, false)]
    [InlineData(30_001, true)]
    public void FinalConfirmationAndTimerFollowTheStrictDeadline(int milliseconds, bool timerFirst)
    {
        var fixture = new Fixture();
        var group = fixture.BeginMatch();
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(group, 1));
        fixture.Clock.Advance(milliseconds);
        bool timely = milliseconds < 30_000;

        if (timerFirst)
            Assert.Equal(timely ? OperationStatus.TooEarly : OperationStatus.Applied, fixture.Service.Expire(group.GroupId));
        var confirmation = fixture.Confirm(group, 2);
        var expiry = fixture.Service.Expire(group.GroupId);

        Assert.Equal(timely ? OperationStatus.Applied : timerFirst ? OperationStatus.Stale : OperationStatus.Expired,
            confirmation);
        Assert.Equal(timely ? OperationStatus.Stale : OperationStatus.Duplicate, expiry);
        Assert.Equal(timely ? GroupStatus.BattleCreated : GroupStatus.Dissolved, fixture.Group(group).Status);
        Assert.Equal(timely ? 1 : 0, fixture.Service.GetPendingBattles().Length);
        Assert.Equal(timely ? null : GroupDissolutionReason.Expired, fixture.Group(group).Reason);
        Assert.Equal(timely ? 1 : 0, fixture.EventCount(MatchmakingEventKind.AllParticipantsConfirmed));
        Assert.Equal(timely ? 0 : 1, fixture.EventCount(MatchmakingEventKind.GroupDissolved));
        Assert.Equal(0, fixture.EventCount(MatchmakingEventKind.ParticipationDeclined));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TimeoutAndRefusalBlockOnlyTheOldPair(bool timeout)
    {
        var fixture = new Fixture();
        fixture.Submit(1, 1, Basic.Key, Other.Key);
        fixture.Submit(2, 2);
        var group = fixture.Match();
        if (timeout)
        {
            fixture.Clock.Advance(30_000);
            Assert.Equal(OperationStatus.Applied, fixture.Service.Expire(group.GroupId));
            Assert.Equal(OperationStatus.Duplicate, fixture.Service.Expire(group.GroupId));
        }
        else
        {
            Assert.Equal(OperationStatus.Applied, fixture.Decline(group, 2));
            Assert.Equal(OperationStatus.Duplicate, fixture.Decline(group, 2));
            Assert.Equal(OperationStatus.Stale, fixture.Decline(group, 1));
        }

        var reason = timeout ? GroupDissolutionReason.Expired : GroupDissolutionReason.Declined;
        Assert.Equal(reason, fixture.Group(group).Reason);
        Assert.Equal(reason, fixture.Service.GetEvents().Last().Reason);
        Assert.Equal(timeout ? 0 : 1, fixture.EventCount(MatchmakingEventKind.ParticipationDeclined));
        Assert.Equal(1, fixture.EventCount(MatchmakingEventKind.GroupDissolved));
        Assert.Null(fixture.ApplicationState(1).GroupId);
        Assert.Null(fixture.ApplicationState(2).GroupId);
        Assert.Null(fixture.Service.TryMatch(fixture.History));
        Assert.Equal(2, fixture.EventCount(MatchmakingEventKind.ApplicationSearching));
        Assert.Equal(OperationStatus.Duplicate,
            fixture.Service.SubmitApplication(Request(1, 1, Other.Key, Basic.Key)));
        Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(5, 1)));
        fixture.Submit(3, 3, Other.Key);
        fixture.Submit(4, 4);

        Assert.Equal(Application(3), fixture.Match().SecondApplicationId);
        var secondAlternative = fixture.Match();
        Assert.Equal(Application(2), secondAlternative.FirstApplicationId);
        Assert.Equal(Application(4), secondAlternative.SecondApplicationId);
    }

    [Fact]
    public void ANewApplicationCanMatchAgainAndOldMessagesLeaveTheNewGroupIntact()
    {
        var fixture = new Fixture();
        var expired = fixture.BeginMatch();
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(expired, 1));
        fixture.Clock.Advance(30_000);
        Assert.Equal(OperationStatus.Expired, fixture.Decline(expired, 2));
        Assert.Equal(GroupDissolutionReason.Expired, fixture.Group(expired).Reason);
        Assert.Equal(0, fixture.EventCount(MatchmakingEventKind.ParticipationDeclined));
        Assert.Equal(OperationStatus.Applied, fixture.Withdraw(1, 1));
        fixture.Submit(3, 1);
        var current = fixture.Match();
        Assert.Equal(Application(2), current.FirstApplicationId);
        Assert.Equal(Application(3), current.SecondApplicationId);
        Assert.NotEqual(expired.GroupId, current.GroupId);

        var events = fixture.Service.GetEvents();
        Assert.Equal(OperationStatus.Duplicate, fixture.Confirm(expired, 1));
        Assert.Equal(OperationStatus.Stale, fixture.Confirm(expired, 2));
        Assert.Equal(OperationStatus.Stale, fixture.Decline(expired, 2));
        Assert.Equal(OperationStatus.Duplicate, fixture.Service.Expire(expired.GroupId));
        Assert.Equal(OperationStatus.Duplicate, fixture.Withdraw(1, 1));
        Assert.Same(current, fixture.Group(current));
        Assert.Equal(current.GroupId, fixture.ApplicationState(2).GroupId);
        Assert.Equal(current.GroupId, fixture.ApplicationState(3).GroupId);
        Assert.Equal<MatchmakingEvent>(events, fixture.Service.GetEvents());
    }

    [Fact]
    public void ChecksGroupAndMembershipBeforeProcessingMessages()
    {
        var fixture = new Fixture();
        var unknown = new GroupId(Guid.NewGuid());
        var group = fixture.BeginMatch();
        Assert.Null(fixture.Service.GetGroup(unknown));
        Assert.Throws<ArgumentNullException>(() => fixture.Service.Confirm(null!));
        Assert.Throws<ArgumentNullException>(() => fixture.Service.TryMatch(null!));
        Assert.Equal(OperationStatus.NotFound, fixture.Service.Confirm(new ParticipationConfirmation(unknown, Player(1))));
        Assert.Equal(OperationStatus.NotFound, fixture.Service.Decline(unknown, Player(1)));
        Assert.Equal(OperationStatus.NotFound, fixture.Service.Expire(unknown));
        Assert.Equal(OperationStatus.Forbidden, fixture.Confirm(group, 3));
        Assert.Equal(OperationStatus.Forbidden, fixture.Decline(group, 3));
        Assert.Same(group, fixture.Group(group));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FinalConfirmationAndRefusalLeaveOnlyTheFirstTerminalOutcome(bool confirmFirst)
    {
        var fixture = new Fixture();
        var group = fixture.BeginMatch();
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(group, 1));

        if (confirmFirst)
        {
            Assert.Equal(OperationStatus.Applied, fixture.Confirm(group, 2));
            Assert.Equal(OperationStatus.Stale, fixture.Decline(group, 2));
        }
        else
        {
            Assert.Equal(OperationStatus.Applied, fixture.Decline(group, 2));
            Assert.Equal(OperationStatus.Stale, fixture.Confirm(group, 2));
        }

        Assert.Equal(confirmFirst ? GroupStatus.BattleCreated : GroupStatus.Dissolved, fixture.Group(group).Status);
        Assert.Equal(confirmFirst ? 1 : 0, fixture.EventCount(MatchmakingEventKind.AllParticipantsConfirmed));
        Assert.Equal(confirmFirst ? 0 : 1, fixture.EventCount(MatchmakingEventKind.ParticipationDeclined));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithdrawalAndFinalConfirmationFollowInputRegistrationOrder(bool confirmFirst)
    {
        var fixture = new Fixture();
        var group = fixture.BeginMatch();
        fixture.Confirm(group, 1);
        fixture.Submit(3, 3);
        fixture.Submit(4, 4);
        using var block = new BlockedMatch(fixture);
        try
        {
            await block.Entered.WaitAsync(Wait);
            Func<OperationStatus> confirm = () => fixture.Confirm(group, 2);
            Func<OperationStatus> withdraw = () => fixture.Withdraw(1, 1);
            var firstReceipt = fixture.Clock.ObserveNextRead();
            var first = Task.Run(confirmFirst ? confirm : withdraw);
            await firstReceipt.WaitAsync(Wait);
            var secondReceipt = fixture.Clock.ObserveNextRead();
            var second = Task.Run(confirmFirst ? withdraw : confirm);
            await secondReceipt.WaitAsync(Wait);
            block.Release();
            Assert.NotNull(await block.Operation.WaitAsync(Wait));
            Assert.Equal(OperationStatus.Applied, await first.WaitAsync(Wait));
            Assert.Equal(OperationStatus.Stale, await second.WaitAsync(Wait));
        }
        finally
        {
            block.Release();
            await block.Operation.WaitAsync(Wait);
        }

        Assert.Equal(confirmFirst ? GroupStatus.BattleCreated : GroupStatus.Dissolved, fixture.Group(group).Status);
        Assert.Equal(confirmFirst ? null : GroupDissolutionReason.Withdrawn, fixture.Group(group).Reason);
        Assert.Equal(confirmFirst ? ApplicationStatus.Consumed : ApplicationStatus.Withdrawn, fixture.ApplicationState(1).Status);
        Assert.Equal(confirmFirst ? ApplicationStatus.Consumed : ApplicationStatus.Searching, fixture.ApplicationState(2).Status);
        Assert.Equal(confirmFirst ? 0 : 1, fixture.EventCount(MatchmakingEventKind.ApplicationWithdrawn));
        Assert.Equal(0, fixture.EventCount(MatchmakingEventKind.ParticipationDeclined));
    }

    [Fact]
    public async Task QueuedConfirmationUsesReceiptTimeRatherThanProcessingTime()
    {
        var fixture = new Fixture();
        var group = fixture.BeginMatch();
        fixture.Confirm(group, 1);
        fixture.Submit(3, 3);
        fixture.Submit(4, 4);
        using var block = new BlockedMatch(fixture);
        try
        {
            await block.Entered.WaitAsync(Wait);
            fixture.Clock.Advance(29_999);
            var confirmationReceipt = fixture.Clock.ObserveNextRead();
            var confirmation = Task.Run(() => fixture.Confirm(group, 2));
            Assert.Equal(group.ConfirmationDeadline.AddMilliseconds(-1), await confirmationReceipt.WaitAsync(Wait));
            fixture.Clock.Advance(1);
            var expiryReceipt = fixture.Clock.ObserveNextRead();
            var expiry = Task.Run(() => fixture.Service.Expire(group.GroupId));
            Assert.Equal(group.ConfirmationDeadline, await expiryReceipt.WaitAsync(Wait));
            block.Release();
            var laterGroup = Assert.IsType<GroupSnapshot>(await block.Operation.WaitAsync(Wait));
            Assert.Equal(group.ConfirmationDeadline.AddSeconds(30), laterGroup.ConfirmationDeadline);
            Assert.Equal(OperationStatus.Applied, await confirmation.WaitAsync(Wait));
            Assert.Equal(OperationStatus.Stale, await expiry.WaitAsync(Wait));
        }
        finally
        {
            block.Release();
            await block.Operation.WaitAsync(Wait);
        }

        Assert.Equal(GroupStatus.BattleCreated, fixture.Group(group).Status);
        var battle = Assert.Single(fixture.Service.GetPendingBattles());
        Assert.Equal(group.ConfirmationDeadline, battle.CreatedAt);
        Assert.Equal(battle.CreatedAt.AddSeconds(30), battle.ConnectDeadline);
        Assert.Equal(0, fixture.EventCount(MatchmakingEventKind.GroupDissolved));
    }

    [Fact]
    public async Task ConcurrentMatchesReserveEachApplicationOnlyOnce()
    {
        var fixture = new Fixture();
        fixture.Submit(1, 1);
        fixture.Submit(2, 2);
        fixture.Submit(3, 3);
        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task<GroupSnapshot?> Find()
        {
            await start.Task;
            return fixture.Service.TryMatch(fixture.History);
        }

        var first = Find();
        var second = Find();
        start.SetResult();
        var results = await Task.WhenAll(first, second).WaitAsync(Wait);

        var group = Assert.Single(results.OfType<GroupSnapshot>());
        Assert.Equal(group.GroupId, fixture.ApplicationState(1).GroupId);
        Assert.Equal(group.GroupId, fixture.ApplicationState(2).GroupId);
        Assert.Equal(Application(3), Assert.Single(fixture.Service.GetSearchingApplications()).ApplicationId);
        Assert.Equal(1, fixture.EventCount(MatchmakingEventKind.CandidatesFound));
    }

    [Fact]
    public void FailedGroupPreparationLeavesApplicationsSearchingAndCanBeRetried()
    {
        var id = Guid.NewGuid();
        var next = Guid.Empty;
        var fixture = new Fixture(() => next);
        fixture.Submit(1, 1);
        fixture.Submit(2, 2);
        fixture.History.BeforeRead = () => fixture.Withdraw(1, 1);
        Assert.Throws<InvalidOperationException>(() => fixture.Match());
        fixture.History.BeforeRead = null;
        Assert.Throws<InvalidOperationException>(() => fixture.Match());
        Assert.Equal(2, fixture.Service.GetSearchingApplications().Length);
        Assert.Equal(0, fixture.EventCount(MatchmakingEventKind.CandidatesFound));
        next = id;
        var group = fixture.Match();

        fixture.Submit(3, 3);
        fixture.Submit(4, 4);
        Assert.Throws<InvalidOperationException>(() => fixture.Match());
        Assert.Equal(2, fixture.Service.GetSearchingApplications().Length);
        Assert.Same(group, fixture.Group(group));
        next = Guid.NewGuid();
        Assert.Equal(Application(3), fixture.Match().FirstApplicationId);
    }

    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);
    private static readonly RuleProfile Basic = new(new RuleProfileKey("basic", 1), 2, 1200, []);
    private static readonly RuleProfile Other = Basic with { Key = new RuleProfileKey("other", 1) };
    private static readonly RuleProfileCatalog Catalog = RuleProfileCatalog.Create([Basic, Other]);

    private static ApplicationRequest Request(int id, int player, params RuleProfileKey[] keys) =>
        new(Application(id), Player(player), new BotRef("bot", "v1"), keys.Length == 0 ? [Basic.Key] : [.. keys]);

    private static ApplicationId Application(int id) => new(new Guid(id, 0, 0, new byte[8]));
    private static PlayerId Player(int id) => new(Application(id).Value);

    private static void AssertConfirmationRequested(MatchmakingEvent request, GroupSnapshot group, int participant)
    {
        Assert.Equal(MatchmakingEventKind.ConfirmationRequested, request.Kind);
        Assert.Equal(group.GroupId, request.GroupId);
        Assert.Equal(Application(participant), request.ApplicationId);
        Assert.Equal(Player(participant), request.PlayerId);
    }

    private sealed class Fixture(Func<Guid>? newGroupId = null)
    {
        internal ManualClock Clock { get; } = new();
        internal MatchHistory History { get; } = new();
        internal MatchmakingService Service => service ??= new MatchmakingService(Clock, Catalog, newGroupId);
        private MatchmakingService? service;

        internal void Submit(int id, int player, params RuleProfileKey[] keys) =>
            Assert.Equal(OperationStatus.Applied, Service.SubmitApplication(Request(id, player, keys)));

        internal GroupSnapshot BeginMatch()
        {
            Submit(1, 1);
            Submit(2, 2);
            return Match();
        }

        internal GroupSnapshot Match() => Assert.IsType<GroupSnapshot>(Service.TryMatch(History));
        internal GroupSnapshot Group(GroupSnapshot group) => Assert.IsType<GroupSnapshot>(Service.GetGroup(group.GroupId));
        internal ApplicationState ApplicationState(int id) => Assert.IsType<ApplicationState>(Service.GetApplication(Application(id)));
        internal int EventCount(MatchmakingEventKind kind) => Service.GetEvents().Count(item => item.Kind == kind);
        internal OperationStatus Confirm(GroupSnapshot group, int player) =>
            Service.Confirm(new ParticipationConfirmation(group.GroupId, Player(player)));
        internal OperationStatus Decline(GroupSnapshot group, int player) => Service.Decline(group.GroupId, Player(player));
        internal OperationStatus Withdraw(int id, int player) => Service.Withdraw(Application(id), Player(player));
    }

    private sealed class ManualClock : TimeProvider
    {
        private long ticks = DateTimeOffset.UnixEpoch.Ticks;
        private TaskCompletionSource<DateTimeOffset>? receipt;

        public override DateTimeOffset GetUtcNow()
        {
            var now = new DateTimeOffset(Interlocked.Read(ref ticks), TimeSpan.Zero);
            Interlocked.Exchange(ref receipt, null)?.SetResult(now);
            return now;
        }

        internal void Advance(int milliseconds) => Interlocked.Add(ref ticks, TimeSpan.FromMilliseconds(milliseconds).Ticks);

        internal Task<DateTimeOffset> ObserveNextRead()
        {
            var source = new TaskCompletionSource<DateTimeOffset>(TaskCreationOptions.RunContinuationsAsynchronously);
            Interlocked.Exchange(ref receipt, source);
            return source.Task;
        }
    }

    private sealed class MatchHistory : IMatchHistory
    {
        internal Action? BeforeRead { get; set; }

        public int CountCompletedBattles(PlayerId first, PlayerId second)
        {
            BeforeRead?.Invoke();
            return 0;
        }
    }

    private sealed class BlockedMatch : IDisposable
    {
        private readonly ManualResetEventSlim release = new();
        internal Task Entered { get; }
        internal Task<GroupSnapshot?> Operation { get; }

        internal BlockedMatch(Fixture fixture)
        {
            var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            Entered = entered.Task;
            fixture.History.BeforeRead = () =>
            {
                entered.TrySetResult();
                if (!release.Wait(Wait))
                    throw new TimeoutException("Queued operation was not released.");
            };
            Operation = Task.Run(() => fixture.Service.TryMatch(fixture.History));
        }

        internal void Release() => release.Set();
        public void Dispose() => release.Dispose();
    }
}
