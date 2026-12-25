using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.Matchmaking.Tests;

public sealed class BattleCreationTests
{
    [Fact]
    public void ConcurrentFinalConfirmationsCreateOneBattleAndKeepPinnedAssignments()
    {
        var fixture = new Fixture();
        var group = fixture.BeginMatch();
        var first = Request(1, 1);
        Assert.Equal(OperationStatus.Conflict,
            fixture.Service.SubmitApplication(first with { Bot = first.Bot with { Version = "v2" } }));
        Assert.Empty(fixture.Service.GetPendingBattles());
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(group, 1));
        Assert.Empty(fixture.Service.GetPendingBattles());
        fixture.Clock.Advance(29_999);

        var results = new OperationStatus[2];
        Parallel.Invoke(() => results[0] = fixture.Confirm(group, 2), () => results[1] = fixture.Confirm(group, 2));
        Assert.Single(results, item => item == OperationStatus.Applied);
        Assert.Single(results, item => item == OperationStatus.Duplicate);

        var battle = Assert.Single(fixture.Service.GetPendingBattles());
        var completed = Assert.IsType<GroupSnapshot>(fixture.Service.GetGroup(group.GroupId));
        Assert.NotEqual(Guid.Empty, battle.BattleId.Value);
        Assert.Equal(battle.BattleId, completed.BattleId);
        Assert.Equal(group.GroupId, battle.GroupId);
        Assert.Equal(fixture.Clock.GetUtcNow(), battle.CreatedAt);
        Assert.Equal(battle.CreatedAt.AddSeconds(30), battle.ConnectDeadline);
        Assert.Equal(Profile, battle.SelectedProfile);
        Assert.Collection(battle.Participants,
            participant => AssertParticipant(participant, first),
            participant => AssertParticipant(participant, Request(2, 2)));
        Assert.NotEqual(battle.Participants[0].FleetId, battle.Participants[1].FleetId);
        Assert.Equal(new[]
        {
            MatchmakingEventKind.ParticipationConfirmed, MatchmakingEventKind.AllParticipantsConfirmed,
            MatchmakingEventKind.CreateBattle, MatchmakingEventKind.BattleCreated,
        }, fixture.Service.GetEvents().TakeLast(4).Select(item => item.Kind));
        Assert.Equal(battle.BattleId, fixture.Service.GetEvents().Last().BattleId);
        fixture.Clock.Advance(2);
        Assert.Equal(OperationStatus.Duplicate, fixture.Confirm(group, 2));
        Assert.Same(battle, fixture.Service.GetBattle(battle.BattleId));
        Assert.Single(fixture.Service.GetPendingBattles());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RetriesDeliveryWithTheOriginalSnapshotAfterReceiverFailure(bool lostAcknowledgment)
    {
        var fixture = new Fixture();
        var battle = fixture.CreateBattle(fixture.BeginMatch());
        var receiver = new Receiver
        {
            FailBeforeAccept = !lostAcknowledgment,
            LoseAcknowledgment = lostAcknowledgment,
        };
        var failed = fixture.Service.DeliverBattle(battle.BattleId, receiver);

        Assert.Equal(BattleDeliveryStatus.Failed, failed.Status);
        Assert.IsType<InvalidOperationException>(failed.Error);
        Assert.Equal(lostAcknowledgment ? 1 : 0, receiver.Accepted.Count);
        Assert.Same(battle, Assert.Single(fixture.Service.GetPendingBattles()));
        fixture.Clock.Advance(35_000);
        Assert.Equal(BattleDeliveryStatus.Delivered, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
        Assert.Equal(BattleDeliveryStatus.AlreadyDelivered, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
        Assert.All(receiver.Deliveries, delivery => Assert.Same(battle, delivery));
        Assert.Equal(2, receiver.Deliveries.Count);
        Assert.Same(battle, Assert.Single(receiver.Accepted).Value);
        Assert.Empty(fixture.Service.GetPendingBattles());
        Assert.True(battle.ConnectDeadline < fixture.Clock.GetUtcNow());

        var changed = battle with { ConnectDeadline = fixture.Clock.GetUtcNow().AddSeconds(30) };
        Assert.Throws<InvalidOperationException>(() => receiver.Accept(changed));
        Assert.Same(battle, receiver.Accepted[battle.BattleId]);
    }

    [Fact]
    public void AcknowledgingAnotherBattleLeavesDeliveryPending()
    {
        var fixture = new Fixture();
        var battle = fixture.CreateBattle(fixture.BeginMatch());
        var unknown = new BattleId(Guid.NewGuid());
        var receiver = new Receiver { Acknowledgment = unknown };

        Assert.Null(fixture.Service.GetBattle(unknown));
        Assert.Throws<ArgumentNullException>(() => fixture.Service.DeliverBattle(battle.BattleId, null!));
        Assert.Equal(BattleDeliveryStatus.NotFound, fixture.Service.DeliverBattle(unknown, receiver).Status);
        Assert.Equal(BattleDeliveryStatus.Conflict, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
        Assert.Same(battle, Assert.Single(fixture.Service.GetPendingBattles()));
        receiver.Acknowledgment = null;
        Assert.Equal(BattleDeliveryStatus.Delivered, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
        Assert.Single(receiver.Accepted);
    }

    [Fact]
    public async Task AnInFlightDeliveryDoesNotBlockStateTransitionsOrSendASecondCopy()
    {
        var fixture = new Fixture();
        var battle = fixture.CreateBattle(fixture.BeginMatch());
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        var wait = TimeSpan.FromSeconds(10);
        var receiver = new Receiver
        {
            BeforeAccept = () =>
            {
                entered.SetResult();
                if (!release.Wait(wait))
                    throw new TimeoutException("Delivery was not released.");
            },
        };
        var delivery = Task.Run(() => fixture.Service.DeliverBattle(battle.BattleId, receiver));
        try
        {
            await entered.Task.WaitAsync(wait);
            Assert.Equal(BattleDeliveryStatus.InProgress, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
            Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(3, 1)));
            IBattleTerminationSink terminal = fixture.Service;
            terminal.Submit(new BattleTermination(battle.BattleId, BattleEndReason.ConnectionCancelled));
            Assert.Equal(BattleDeliveryStatus.AlreadyDelivered, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
            Assert.Empty(fixture.Service.GetPendingBattles());
            fixture.Submit(3, 1);
        }
        finally
        {
            release.Set();
            Assert.Equal(BattleDeliveryStatus.Delivered, (await delivery.WaitAsync(wait)).Status);
        }

        Assert.Same(battle, Assert.Single(receiver.Deliveries));
        Assert.Equal(new PlayerParticipation(Application(3), null), fixture.Service.GetParticipation(Player(1)));
    }

    [Theory]
    [InlineData(BattleEndReason.ConnectionCancelled)]
    [InlineData(BattleEndReason.Victory)]
    [InlineData(BattleEndReason.Draw)]
    [InlineData(BattleEndReason.InitializationFailed)]
    [InlineData(BattleEndReason.SimulationFailed)]
    public void OnlyTheCurrentTerminalNotificationReleasesParticipation(BattleEndReason reason)
    {
        var fixture = new Fixture();
        var group = fixture.BeginMatch();
        Assert.Equal(new PlayerParticipation(Application(1), null), fixture.Service.GetParticipation(Player(1)));
        var battle = fixture.CreateBattle(group);
        var ended = new BattleTermination(battle.BattleId, reason);
        var conflicting = ended with { Reason = reason == BattleEndReason.Victory ? BattleEndReason.Draw : BattleEndReason.Victory };
        Assert.Equal(new PlayerParticipation(null, battle.BattleId), fixture.Service.GetParticipation(Player(1)));
        Assert.Equal(new PlayerParticipation(null, battle.BattleId), fixture.Service.GetParticipation(Player(2)));
        Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(3, 1)));
        Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(4, 2)));
        Assert.Null(fixture.Service.GetApplication(Application(3)));
        Assert.Null(fixture.Service.GetApplication(Application(4)));
        Assert.Throws<ArgumentNullException>(() => fixture.Service.Terminate(null!));
        Assert.Equal(OperationStatus.Invalid, fixture.Service.Terminate(ended with { Reason = (BattleEndReason)(-1) }));
        Assert.Equal(OperationStatus.NotFound, fixture.Service.Terminate(ended with { BattleId = new BattleId(Guid.NewGuid()) }));
        Assert.Same(battle, Assert.Single(fixture.Service.GetPendingBattles()));

        var receiver = new Receiver();
        Assert.Equal(BattleDeliveryStatus.Delivered, fixture.Service.DeliverBattle(battle.BattleId, receiver).Status);
        Assert.Equal(OperationStatus.Busy, fixture.Service.SubmitApplication(Request(3, 1)));
        Assert.Equal(OperationStatus.Stale, fixture.Service.Withdraw(Application(1), Player(1)));
        Assert.Equal(OperationStatus.Applied, fixture.Service.Terminate(ended));
        Assert.Null(fixture.Service.GetParticipation(Player(1)));
        Assert.Null(fixture.Service.GetParticipation(Player(2)));

        fixture.Submit(3, 1);
        fixture.Submit(4, 2);
        var next = fixture.Match();
        Assert.Equal(OperationStatus.Duplicate, fixture.Service.Terminate(ended));
        Assert.Equal(OperationStatus.Conflict, fixture.Service.Terminate(conflicting));
        Assert.Equal(OperationStatus.Duplicate, fixture.Confirm(group, 2));
        Assert.Equal(OperationStatus.Stale, fixture.Service.Withdraw(Application(1), Player(1)));
        Assert.Same(next, fixture.Service.GetGroup(next.GroupId));
        Assert.Equal(new PlayerParticipation(Application(3), null), fixture.Service.GetParticipation(Player(1)));
        var nextBattle = fixture.CreateBattle(next);
        Assert.NotEqual(battle.BattleId, nextBattle.BattleId);
        Assert.Equal(OperationStatus.Duplicate, fixture.Service.Terminate(ended));
        Assert.Equal(OperationStatus.Conflict, fixture.Service.Terminate(conflicting));
        Assert.Equal(new PlayerParticipation(null, nextBattle.BattleId), fixture.Service.GetParticipation(Player(1)));
        Assert.Equal(new PlayerParticipation(null, nextBattle.BattleId), fixture.Service.GetParticipation(Player(2)));
    }

    [Fact]
    public void InvalidOrConflictingIdsLeaveTheGroupAndParticipationIntact()
    {
        var ids = new Queue<Guid>();
        var fixture = new Fixture(ids.Dequeue);
        var firstGroup = fixture.BeginMatch();
        var priorBattle = Id(101);
        AddIds(ids, priorBattle, Id(102), Id(103));
        fixture.CreateBattle(firstGroup);
        fixture.Submit(3, 3);
        fixture.Submit(4, 4);
        var second = fixture.Match();
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(second, 3));
        var awaiting = Assert.IsType<GroupSnapshot>(fixture.Service.GetGroup(second.GroupId));
        var events = fixture.Service.GetEvents();

        ids.Enqueue(Guid.Empty);
        Assert.Throws<InvalidOperationException>(() => fixture.Confirm(second, 4));
        AddIds(ids, Id(104), Id(105), Id(105));
        Assert.Throws<InvalidOperationException>(() => fixture.Confirm(second, 4));
        AddIds(ids, priorBattle, Id(106), Id(107));
        Assert.Throws<InvalidOperationException>(() => fixture.Confirm(second, 4));
        Assert.Same(awaiting, fixture.Service.GetGroup(second.GroupId));
        Assert.Equal<ApplicationId?>(Application(3), fixture.Service.GetParticipation(Player(3))?.ApplicationId);
        Assert.Equal<ApplicationId?>(Application(4), fixture.Service.GetParticipation(Player(4))?.ApplicationId);
        Assert.Equal<MatchmakingEvent>(events, fixture.Service.GetEvents());
        Assert.Single(fixture.Service.GetPendingBattles());

        AddIds(ids, Id(108), Id(109), Id(110));
        Assert.Equal(OperationStatus.Applied, fixture.Confirm(second, 4));
        Assert.Equal(2, fixture.Service.GetPendingBattles().Length);
    }

    [Fact]
    public void DeliveryCannotStartFromWithinAStateTransition()
    {
        var fixture = new Fixture();
        var battle = fixture.CreateBattle(fixture.BeginMatch());
        fixture.Submit(3, 3);
        fixture.Submit(4, 4);
        var receiver = new Receiver();

        Assert.Throws<InvalidOperationException>(() => fixture.Service.TryMatch(
            new History(() => fixture.Service.DeliverBattle(battle.BattleId, receiver))));
        Assert.Empty(receiver.Deliveries);
        Assert.Same(battle, Assert.Single(fixture.Service.GetPendingBattles()));
    }

    private static void AssertParticipant(BattleParticipant participant, ApplicationRequest request)
    {
        Assert.Equal(request.PlayerId, participant.PlayerId);
        Assert.Equal(request.ApplicationId, participant.ApplicationId);
        Assert.Equal(request.Bot, participant.Bot);
        Assert.NotEqual(Guid.Empty, participant.FleetId.Value);
    }

    private static void AddIds(Queue<Guid> queue, params Guid[] ids)
    {
        foreach (var id in ids)
            queue.Enqueue(id);
    }

    private static readonly RuleProfile Profile = new(new RuleProfileKey("basic", 1), 2, 1200, []);
    private static readonly RuleProfileCatalog Catalog = RuleProfileCatalog.Create([Profile]);
    private static ApplicationRequest Request(int id, int player) =>
        new(Application(id), Player(player), new BotRef($"bot-{player}", $"v{player}"), [Profile.Key]);
    private static ApplicationId Application(int id) => new(Id(id));
    private static PlayerId Player(int id) => new(Id(id));
    private static Guid Id(int id) => new(id, 0, 0, new byte[8]);

    private sealed class Fixture
    {
        internal Fixture(Func<Guid>? newBattleEntityId = null) =>
            Service = new MatchmakingService(Clock, Catalog, newBattleEntityId: newBattleEntityId);

        internal ManualClock Clock { get; } = new();
        internal MatchmakingService Service { get; }
        internal void Submit(int id, int player) =>
            Assert.Equal(OperationStatus.Applied, Service.SubmitApplication(Request(id, player)));
        internal GroupSnapshot Match() => Assert.IsType<GroupSnapshot>(Service.TryMatch(new History()));
        internal GroupSnapshot BeginMatch()
        {
            Submit(1, 1);
            Submit(2, 2);
            return Match();
        }

        internal OperationStatus Confirm(GroupSnapshot group, int player) =>
            Service.Confirm(new ParticipationConfirmation(group.GroupId, Player(player)));
        internal BattleCreated CreateBattle(GroupSnapshot group)
        {
            Assert.Equal(OperationStatus.Applied, Confirm(group, 1));
            Assert.Equal(OperationStatus.Applied, Confirm(group, 2));
            var completed = Assert.IsType<GroupSnapshot>(Service.GetGroup(group.GroupId));
            return Assert.IsType<BattleCreated>(Service.GetBattle(Assert.IsType<BattleId>(completed.BattleId)));
        }
    }

    private sealed class ManualClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UnixEpoch;
        public override DateTimeOffset GetUtcNow() => now;
        internal void Advance(int milliseconds) => now = now.AddMilliseconds(milliseconds);
    }

    private sealed class History(Action? beforeRead = null) : IMatchHistory
    {
        public int CountCompletedBattles(PlayerId first, PlayerId second)
        {
            beforeRead?.Invoke();
            return 0;
        }
    }

    private sealed class Receiver : IBattleInitializer
    {
        internal List<BattleCreated> Deliveries { get; } = new();
        internal Dictionary<BattleId, BattleCreated> Accepted { get; } = new();
        internal bool FailBeforeAccept { get; set; }
        internal bool LoseAcknowledgment { get; set; }
        internal BattleId? Acknowledgment { get; set; }
        internal Action? BeforeAccept { get; init; }

        public BattleId Accept(BattleCreated battle)
        {
            Deliveries.Add(battle);
            BeforeAccept?.Invoke();
            if (FailBeforeAccept)
            {
                FailBeforeAccept = false;
                throw new InvalidOperationException("Receiver unavailable.");
            }
            if (Accepted.TryGetValue(battle.BattleId, out var saved) && saved != battle)
                throw new InvalidOperationException("Conflicting battle contents.");

            Accepted.TryAdd(battle.BattleId, battle);
            if (LoseAcknowledgment)
            {
                LoseAcknowledgment = false;
                throw new InvalidOperationException("Acknowledgment lost.");
            }
            return Acknowledgment ?? battle.BattleId;
        }
    }
}
