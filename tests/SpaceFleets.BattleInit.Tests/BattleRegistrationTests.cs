using System;
using System.Linq;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleRegistrationTests
{
    [Fact]
    public void RejectsMissingIdsAndInconsistentConnectionWindows()
    {
        var battle = CreateBattle();
        Assert.Throws<ArgumentNullException>(() => CreateRegistry().Accept(null!));
        AssertRejected(battle,
            battle with { BattleId = default },
            battle with { GroupId = default },
            battle with { ConnectDeadline = battle.CreatedAt },
            battle with { ConnectDeadline = battle.ConnectDeadline.AddTicks(-1) },
            battle with { ConnectDeadline = battle.ConnectDeadline.AddTicks(1) },
            battle with { CreatedAt = DateTimeOffset.MaxValue });
    }

    [Fact]
    public void RequiresTwoDistinctPlayersApplicationsAndFleetsWithPinnedBots()
    {
        var battle = CreateBattle();
        var first = battle.Participants[0];
        var second = battle.Participants[1];
        BattleCreated WithFirst(BattleParticipant participant) => battle with { Participants = [participant, second] };

        AssertRejected(battle,
            battle with { Participants = default },
            battle with { Participants = [] },
            battle with { Participants = [first] },
            battle with { Participants = [first, second, Participant()] },
            battle with { Participants = [first, null!] },
            WithFirst(null!),
            WithFirst(first with { PlayerId = default }),
            WithFirst(first with { ApplicationId = default }),
            WithFirst(first with { FleetId = default }),
            WithFirst(first with { PlayerId = second.PlayerId }),
            WithFirst(first with { ApplicationId = second.ApplicationId }),
            WithFirst(first with { FleetId = second.FleetId }),
            WithFirst(first with { Bot = null! }),
            WithFirst(first with { Bot = new BotRef(" ", "v1") }),
            WithFirst(first with { Bot = new BotRef("bot", "") }));
    }

    [Fact]
    public void RejectsIncompleteProfilesIncludingNestedRulesAndParameters()
    {
        var battle = CreateBattle();
        var profile = battle.SelectedProfile;
        var rule = profile.Rules[0];
        var parameter = rule.Parameters[0];
        BattleCreated WithProfile(RuleProfile value) => battle with { SelectedProfile = value };
        BattleCreated WithRule(RuleDefinition value) => WithProfile(profile with { Rules = [value] });

        AssertRejected(battle,
            WithProfile(null!),
            WithProfile(profile with { Key = new RuleProfileKey(" ", 1) }),
            WithProfile(profile with { Key = new RuleProfileKey("basic", 0) }),
            WithProfile(profile with { FleetCount = 3 }),
            WithProfile(profile with { MaxTicks = 1199 }),
            WithProfile(profile with { Rules = default }),
            WithProfile(profile with { Rules = [rule, rule] }),
            WithRule(null!),
            WithRule(rule with { RuleId = "" }),
            WithRule(rule with { Version = 0 }),
            WithRule(rule with { Parameters = default }),
            WithRule(rule with { Parameters = [null!] }),
            WithRule(rule with { Parameters = [parameter, parameter] }),
            WithRule(rule with { Parameters = [parameter with { Name = "" }] }),
            WithRule(rule with { Parameters = [parameter with { Value = " " }] }),
            WithRule(rule with { Parameters = [parameter with { Unit = "" }] }));
    }

    private static void AssertRejected(BattleCreated valid, params BattleCreated[] invalid)
    {
        foreach (var candidate in invalid)
        {
            var registry = CreateRegistry();
            Assert.Throws<ArgumentException>(() => registry.Accept(candidate));
            Assert.Null(registry.GetBattle(candidate.BattleId));
            Assert.Equal(valid.BattleId, registry.Accept(valid));
        }
    }

    [Fact]
    public void AcceptThroughContractAcknowledgesStructuralReplayAndKeepsTheOriginal()
    {
        var registry = CreateRegistry();
        IBattleInitializer initializer = registry;
        var battle = CreateBattle();
        var replay = Copy(battle);

        Assert.Null(registry.GetBattle(battle.BattleId));
        Assert.Equal(battle.BattleId, initializer.Accept(battle));
        Assert.Equal(battle.BattleId, initializer.Accept(replay));
        Assert.Same(battle, registry.GetBattle(battle.BattleId));
    }

    [Fact]
    public void RegistrationsWithDifferentIdsRemainIndependent()
    {
        var registry = CreateRegistry();
        var first = CreateBattle();
        var second = CreateBattle();

        Assert.Equal(first.BattleId, registry.Accept(first));
        Assert.Equal(second.BattleId, registry.Accept(second));
        Assert.Same(first, registry.GetBattle(first.BattleId));
        Assert.Same(second, registry.GetBattle(second.BattleId));
    }

    [Fact]
    public void ChangedContentUnderTheSameIdCannotReplaceTheAcceptedSnapshot()
    {
        var registry = CreateRegistry();
        var battle = CreateBattle();
        registry.Accept(battle);
        var first = battle.Participants[0];
        var second = battle.Participants[1];
        BattleCreated[] conflicts =
        [
            battle with { GroupId = new GroupId(Guid.NewGuid()) },
            battle with { ConnectDeadline = battle.ConnectDeadline.AddSeconds(1) },
            battle with { Participants = [second, first] },
            battle with { Participants = [first with { Bot = first.Bot with { Version = "v2" } }, second] },
            battle with { SelectedProfile = battle.SelectedProfile with { Key = new RuleProfileKey("basic", 2) } },
            battle with { SelectedProfile = Profile("99") }
        ];

        foreach (var conflict in conflicts)
        {
            var error = Assert.Throws<BattleConflictException>(() => registry.Accept(conflict));
            Assert.Equal(battle.BattleId, error.BattleId);
            Assert.Same(battle, registry.GetBattle(battle.BattleId));
        }

        Assert.Equal(battle.BattleId, registry.Accept(Copy(battle)));
    }

    [Fact]
    public async Task ConcurrentIdenticalDeliveriesAllAcknowledgeOneSnapshot()
    {
        var registry = CreateRegistry();
        var battle = CreateBattle();
        var copies = Enumerable.Range(0, 16).Select(_ => Copy(battle)).ToArray();
        var results = await StartTogether(copies, registry.Accept);

        Assert.All(results, id => Assert.Equal(battle.BattleId, id));
        var stored = registry.GetBattle(battle.BattleId);
        Assert.Contains(copies, copy => ReferenceEquals(copy, stored));
        Assert.Equal(battle.BattleId, registry.Accept(battle));
        Assert.Same(stored, registry.GetBattle(battle.BattleId));
    }

    [Fact]
    public async Task ConcurrentConflictingDeliveriesKeepExactlyTheSuccessfulSnapshot()
    {
        var registry = CreateRegistry();
        var first = CreateBattle();
        BattleCreated[] candidates = [first, first with { SelectedProfile = Profile("99") }];
        var errors = await StartTogether(candidates, candidate =>
            Record.Exception(() => Assert.Equal(first.BattleId, registry.Accept(candidate))));

        Assert.Single(errors, error => error is null);
        var winner = errors[0] is null ? 0 : 1;
        var conflict = Assert.IsType<BattleConflictException>(errors[1 - winner]);
        Assert.Equal(first.BattleId, conflict.BattleId);
        var accepted = candidates[winner];
        Assert.Same(accepted, registry.GetBattle(first.BattleId));
        Assert.Equal(first.BattleId, registry.Accept(accepted));
        Assert.Throws<BattleConflictException>(() => registry.Accept(candidates[1 - winner]));
        Assert.Same(accepted, registry.GetBattle(first.BattleId));
    }

    private static BattleInitializer CreateRegistry() =>
        new(new BattleClock(), new TestSink(_ => { }));

    private static BattleCreated Copy(BattleCreated battle) =>
        battle with
        {
            Participants = [.. battle.Participants.Select(player => player with { Bot = player.Bot with { } })],
            SelectedProfile = Profile("100")
        };
}
