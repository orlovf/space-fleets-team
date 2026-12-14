using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.Matchmaking.Tests;

public sealed class OpponentSelectionTests
{
    private static readonly RuleProfile Basic = new(new RuleProfileKey("basic", 1), 2, 1200, []);
    private static readonly RuleProfile OtherVersion = Basic with { Key = new RuleProfileKey("basic", 2) };
    private static readonly RuleProfileCatalog Catalog = RuleProfileCatalog.Create([Basic, OtherVersion]);
    private static readonly IReadOnlySet<(ApplicationId, ApplicationId)> NoExclusions =
        new HashSet<(ApplicationId, ApplicationId)>();

    [Theory]
    [InlineData(null, 2)]
    [InlineData(BattleOutcome.ConnectionCancelled, 2)]
    [InlineData(BattleOutcome.Victory, 3)]
    [InlineData(BattleOutcome.Draw, 3)]
    public void OnlyCompletedBattlesChangeThePartnerForTheSameCandidates(BattleOutcome? outcome, int expected)
    {
        var first = Application(1, 1);
        var second = Application(2, 2);
        var third = Application(3, 3);
        var history = new TestHistory();
        if (outcome is { } result)
            history.Record(Id(50), second.PlayerId, first.PlayerId, result);

        var match = MatchSelector.Select([third, first, second], NoExclusions, history, Catalog);

        Assert.Equal(first, match?.First);
        Assert.Equal(new ApplicationId(Id(expected)), match?.Second.ApplicationId);
        Assert.Equal(Basic, match?.Profile);
    }

    [Fact]
    public void APartnerWithFewerDistinctCompletedBattlesWins()
    {
        var first = Application(1, 1);
        var second = Application(2, 2);
        var third = Application(3, 3);
        var history = new TestHistory();
        history.Record(Id(50), first.PlayerId, second.PlayerId, BattleOutcome.Victory);
        history.Record(Id(51), first.PlayerId, second.PlayerId, BattleOutcome.Draw);
        history.Record(Id(52), first.PlayerId, third.PlayerId, BattleOutcome.Draw);
        history.Record(Id(52), third.PlayerId, first.PlayerId, BattleOutcome.Draw);
        history.Record(Id(53), third.PlayerId, second.PlayerId, BattleOutcome.Victory);

        Assert.Equal(third, MatchSelector.Select([third, second, first], NoExclusions, history, Catalog)?.Second);
    }

    [Fact]
    public void TheFirstApplicationWithAnOpponentTakesPrecedenceOverLaterPairs()
    {
        var first = Application(5, 1);
        var second = Application(2, 2, 1);
        var third = Application(3, 3, 1);
        var history = new TestHistory();
        history.Record(Id(50), first.PlayerId, second.PlayerId, BattleOutcome.Draw);
        history.Record(Id(51), first.PlayerId, third.PlayerId, BattleOutcome.Victory);

        var match = MatchSelector.Select([third, second, first], NoExclusions, history, Catalog);

        Assert.Equal((first, second, Basic), match);
        Assert.Equal(new[] { (first.PlayerId, second.PlayerId), (first.PlayerId, third.PlayerId) }, history.Reads);
    }

    [Theory]
    [InlineData(false, 8)]
    [InlineData(true, 2)]
    public void TiesUseSubmissionTimeThenApplicationIdRegardlessOfInputOrder(bool sameTime, int expected)
    {
        var first = Application(1, 1);
        var older = Application(8, 2, 1);
        var smallerId = Application(2, 3, sameTime ? 1 : 2);
        var history = new TestHistory();
        history.Record(Id(50), older.PlayerId, first.PlayerId, BattleOutcome.Draw);
        history.Record(Id(51), first.PlayerId, smallerId.PlayerId, BattleOutcome.Victory);
        ApplicationSnapshot[] candidates = [smallerId, first, older];
        var original = candidates.ToArray();

        var forward = MatchSelector.Select(candidates, NoExclusions, history, Catalog);
        var reverse = MatchSelector.Select(candidates.Reverse(), NoExclusions, history, Catalog);

        Assert.Equal(first, forward?.First);
        Assert.Equal(new ApplicationId(Id(expected)), forward?.Second.ApplicationId);
        Assert.Equal(forward, reverse);
        Assert.Equal(original, candidates);
    }

    [Fact]
    public void AnIncompatibleOldestApplicationDoesNotBlockALaterPair()
    {
        var first = Application(1, 1);
        var second = Application(2, 2) with { AcceptedProfiles = [OtherVersion.Key] };
        var third = Application(3, 3) with { AcceptedProfiles = [OtherVersion.Key] };
        var history = new TestHistory();

        Assert.Null(MatchSelector.Select([second, first], NoExclusions, history, Catalog));
        Assert.Empty(history.Reads);

        var match = MatchSelector.Select([third, second, first], NoExclusions, history, Catalog);

        Assert.Equal((second, third, OtherVersion), match);
        Assert.Equal((second.PlayerId, third.PlayerId), Assert.Single(history.Reads));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ExcludedPairsAreSkippedInEitherOrderAndPlayersCannotMatchThemselves(bool reversePair)
    {
        var first = Application(1, 1);
        var excludedOpponent = Application(2, 2);
        var samePlayer = Application(3, 1);
        var eligible = Application(4, 3);
        var exclusion = reversePair
            ? (excludedOpponent.ApplicationId, first.ApplicationId)
            : (first.ApplicationId, excludedOpponent.ApplicationId);
        var excluded = new HashSet<(ApplicationId, ApplicationId)> { exclusion };
        var history = new TestHistory();

        Assert.Null(MatchSelector.Select([samePlayer, first], excluded, history, Catalog));
        Assert.Null(MatchSelector.Select([excludedOpponent, first], excluded, history, Catalog));
        var match = MatchSelector.Select([eligible, samePlayer, excludedOpponent, first], excluded, history, Catalog);

        Assert.Equal((first, eligible, Basic), match);
        Assert.Equal((first.PlayerId, eligible.PlayerId), Assert.Single(history.Reads));
        Assert.Equal(exclusion, Assert.Single(excluded));
    }

    [Fact]
    public void HistoryReadFailureDoesNotModifyTheApplications()
    {
        ApplicationSnapshot[] candidates = [Application(2, 2), Application(1, 1)];
        var original = candidates.ToArray();
        var failure = new InvalidOperationException("History unavailable.");
        var history = new TestHistory { BeforeRead = () => throw failure };

        Assert.Same(failure, Assert.Throws<InvalidOperationException>(
            () => MatchSelector.Select(candidates, NoExclusions, history, Catalog)));
        Assert.Equal(original, candidates);
    }

    private static ApplicationSnapshot Application(int id, int player, int submittedAt = 0) =>
        new(new ApplicationId(Id(id)), new PlayerId(Id(player)), [Basic.Key],
            DateTimeOffset.UnixEpoch.AddMilliseconds(submittedAt));

    private static Guid Id(int value) => new(value, 0, 0, new byte[8]);

    public enum BattleOutcome { ConnectionCancelled, Victory, Draw }

    private sealed class TestHistory : IMatchHistory
    {
        private readonly Dictionary<Guid, (PlayerId First, PlayerId Second, BattleOutcome Outcome)> battles = new();

        internal List<(PlayerId, PlayerId)> Reads { get; } = new();
        internal Action? BeforeRead { get; init; }

        internal void Record(Guid id, PlayerId first, PlayerId second, BattleOutcome outcome) =>
            battles.TryAdd(id, (first, second, outcome));

        public int CountCompletedBattles(PlayerId first, PlayerId second)
        {
            BeforeRead?.Invoke();
            Reads.Add((first, second));
            return battles.Values.Count(battle =>
                battle.Outcome is BattleOutcome.Victory or BattleOutcome.Draw &&
                ((battle.First, battle.Second) == (first, second) ||
                 (battle.First, battle.Second) == (second, first)));
        }
    }
}
