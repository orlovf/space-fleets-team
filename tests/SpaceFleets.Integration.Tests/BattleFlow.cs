using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.Integration.Tests;

internal sealed class Sink(Action<BattleTermination> submit) : IBattleTerminationSink
{
    public void Submit(BattleTermination termination) => submit(termination);
}

internal sealed class BattleFlow : TimeProvider, IMatchHistory
{
    internal static readonly RuleProfile Limited = new(new RuleProfileKey("basic", 1), 2, 1200,
        [new RuleDefinition("fuel", 1, [new RuleParameter("capacity", "5", "units"), new RuleParameter("cost", "1", "units")])]);
    internal static readonly RuleProfile Free = new(new RuleProfileKey("basic", 2), 2, 1200, []);
    private static readonly BotRef FirstBot = new("pilot", "v1");
    private static readonly BotRef SecondBot = new("pilot", "v2");
    private int nextId = 1000;

    internal BattleFlow(Func<MatchmakingService, IBattleTerminationSink>? decorate = null,
        Func<LocalTestBot>? secondBot = null)
    {
        // F-02 normalizes the parameter order before the group confirms the profile.
        var fuel = Limited.Rules[0];
        var unordered = fuel with { Parameters = fuel.Parameters.Reverse().ToImmutableArray() };
        var profiles = RuleProfileCatalog.Create([Free, Limited with { Rules = [unordered] }]);
        Matchmaking = new MatchmakingService(this, profiles, NextId, NextId);
        Initializer = new BattleInitializer(this, decorate?.Invoke(Matchmaking) ?? Matchmaking);
        var bots = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [FirstBot] = () => Track(FirstBot, new LocalTestBot()),
            [SecondBot] = () => Track(SecondBot, secondBot?.Invoke() ?? new LocalTestBot())
        }, (_, stage) => Stages.Add(stage.ToString()));
        var world = new WorldSetup(_ => Stages.Add("World"));
        Factory = new BattleScopeFactory((scope, battle) =>
        {
            bots.Register(scope, battle);
            world.Register(scope, battle);
        }, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>> { [("fuel", 1)] = (_, _) => { } });
    }

    internal DateTimeOffset Now { get; set; } = DateTimeOffset.UnixEpoch;
    internal MatchmakingService Matchmaking { get; }
    internal BattleInitializer Initializer { get; }
    internal BattleScopeFactory Factory { get; }
    internal List<(BotRef Reference, LocalTestBot Bot)> Bots { get; } = new();
    internal List<string> Stages { get; } = new();

    internal Action? BeforeClockRead { get; set; }

    public override DateTimeOffset GetUtcNow()
    {
        BeforeClockRead?.Invoke();
        return Now;
    }
    public int CountCompletedBattles(PlayerId first, PlayerId second) => 0;

    private Guid NextId() => new(++nextId, 0, 0, new byte[8]);

    private LocalTestBot Track(BotRef reference, LocalTestBot bot)
    {
        Bots.Add((reference, bot));
        return bot;
    }

    internal ApplicationRequest NewRequest(int player) =>
        new(new ApplicationId(NextId()), new PlayerId(new Guid(player, 0, 0, new byte[8])),
            player % 2 == 1 ? FirstBot : SecondBot, [Free.Key, Limited.Key]);

    internal BattleCreated CreateBattle(int firstPlayer = 1, bool limited = true, TimeSpan confirmationDelay = default)
    {
        var first = NewRequest(firstPlayer);
        var second = NewRequest(firstPlayer + 1) with
        {
            AcceptedProfiles = limited ? [Limited.Key, Free.Key] : [Free.Key]
        };
        Assert.Equal(OperationStatus.Applied, Matchmaking.SubmitApplication(first));
        Assert.Equal(OperationStatus.Applied, Matchmaking.SubmitApplication(second));
        var group = Assert.IsType<GroupSnapshot>(Matchmaking.TryMatch(this));
        Assert.Equal(GroupStatus.Awaiting, group.Status);
        Assert.Equal(first.ApplicationId, group.FirstApplicationId);
        Assert.Equal(second.ApplicationId, group.SecondApplicationId);
        Assert.Equal(limited ? Limited : Free, group.SelectedProfile);
        Assert.Equal(OperationStatus.Applied, Matchmaking.Confirm(new(group.GroupId, second.PlayerId)));
        Assert.Null(Matchmaking.GetGroup(group.GroupId)!.BattleId);
        Now += confirmationDelay;
        Assert.Equal(OperationStatus.Applied, Matchmaking.Confirm(new(group.GroupId, first.PlayerId)));
        var completed = Assert.IsType<GroupSnapshot>(Matchmaking.GetGroup(group.GroupId));
        Assert.Equal(GroupStatus.BattleCreated, completed.Status);
        var id = Assert.IsType<BattleId>(completed.BattleId);
        var battle = Assert.IsType<BattleCreated>(Matchmaking.GetBattle(id));
        Assert.Equal(id, battle.BattleId);
        Assert.Equal(group.GroupId, battle.GroupId);
        Assert.Equal(group.SelectedProfile, battle.SelectedProfile);
        Assert.Equal(Now, battle.CreatedAt);
        Assert.Equal(Now.AddSeconds(30), battle.ConnectDeadline);
        Assert.Collection(battle.Participants, p => CheckParticipant(first, p), p => CheckParticipant(second, p));
        Assert.NotEqual(battle.Participants[0].FleetId, battle.Participants[1].FleetId);
        return battle;
    }

    private void CheckParticipant(ApplicationRequest request, BattleParticipant participant)
    {
        Assert.Equal(request.PlayerId, participant.PlayerId);
        Assert.Equal(request.ApplicationId, participant.ApplicationId);
        Assert.Equal(request.Bot, participant.Bot);
        Assert.NotEqual(default, participant.FleetId);
        var application = Assert.IsType<ApplicationState>(Matchmaking.GetApplication(request.ApplicationId));
        Assert.Equal(ApplicationStatus.Consumed, application.Status);
        Assert.Equal(request.Bot, application.Bot);
    }

    internal void Deliver(BattleCreated battle)
    {
        Assert.Equal(BattleDeliveryStatus.Delivered, Matchmaking.DeliverBattle(battle.BattleId, Initializer).Status);
        Assert.Equal(battle, Initializer.GetBattle(battle.BattleId));
    }

    internal void ConnectBoth(BattleCreated battle)
    {
        Assert.Equal(ConnectionResult.Connected, Initializer.Connect(battle.BattleId, battle.Participants[1].PlayerId));
        Assert.Equal(ConnectionResult.Started, Initializer.Connect(battle.BattleId, battle.Participants[0].PlayerId));
    }

    internal void AssertBusy(BattleCreated battle)
    {
        foreach (var participant in battle.Participants)
        {
            Assert.Equal(new PlayerParticipation(null, battle.BattleId), Matchmaking.GetParticipation(participant.PlayerId));
            var request = new ApplicationRequest(new ApplicationId(NextId()), participant.PlayerId, participant.Bot, [Free.Key]);
            Assert.Equal(OperationStatus.Busy, Matchmaking.SubmitApplication(request));
        }
    }
}
