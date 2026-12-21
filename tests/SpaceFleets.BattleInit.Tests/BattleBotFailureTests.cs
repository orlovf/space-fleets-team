using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleBotFailureTests
{
    private readonly List<string> calls = new();

    [Fact]
    public void MissingSecondVersionDoesNotFallBackToFirst()
    {
        var battle = CreateBattle();
        var second = battle.Participants[1];
        var missing = second with { Bot = second.Bot with { Version = "v2" } };
        AssertFailure<NotSupportedException>(battle with { Participants = [battle.Participants[0], missing] },
            () => new ProbeBot(calls, 1));
        Assert.Equal(new[] { "dispose 1" }, calls);
    }

    [Fact]
    public void SecondConstructorFailureReleasesFirstBeforeAnyBinding()
    {
        var failure = new FormatException();
        var error = AssertFailure<FormatException>(CreateBattle(),
            CreatePair(() => throw failure));
        Assert.Same(failure, error);
        Assert.Equal(new[] { "create 1", "create 2", "dispose 1" }, calls);
    }

    [Fact]
    public void NullSecondBotReleasesFirstBeforeAnyBinding()
    {
        AssertFailure<ArgumentNullException>(CreateBattle(), CreatePair(() => null!));
        Assert.Equal(new[] { "create 1", "create 2", "dispose 1" }, calls);
    }

    [Fact]
    public void SharedInstanceIsRejectedBeforeBindingAndDisposedOnce()
    {
        var shared = new ProbeBot(calls, 1);
        AssertFailure<InvalidOperationException>(CreateBattle(), () => shared);
        Assert.Equal(new[] { "dispose 1" }, calls);
    }

    [Fact]
    public void SecondBindingFailureReleasesBothInReverseOrder()
    {
        var failure = new FormatException();
        var error = AssertFailure<FormatException>(CreateBattle(),
            CreatePair(() => new ProbeBot(calls, 2, failure)), BotSetupStage.Created);
        Assert.Same(failure, error);
        Assert.Equal(new[] { "create 1", "create 2", "bind 1", "bind 2", "dispose 2", "dispose 1" }, calls);
    }

    private Func<IBattleBot> CreatePair(Func<IBattleBot> createSecond)
    {
        var count = 0;
        return () =>
        {
            calls.Add($"create {++count}");
            return count == 1 ? new ProbeBot(calls, 1) : createSecond();
        };
    }

    private static T AssertFailure<T>(BattleCreated battle, Func<IBattleBot> create,
        params BotSetupStage[] expectedStages) where T : Exception
    {
        var sent = new List<BattleTermination>();
        var registry = new BattleInitializer(new BattleClock(), new TestSink(sent.Add));
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[0].PlayerId);
        Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[1].PlayerId));

        var stages = new List<BotSetupStage>();
        var catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [battle.Participants[0].Bot] = create
        }, (_, stage) => stages.Add(stage));
        var factory = new BattleScopeFactory(catalog.Register,
            new Dictionary<(string, int), Action<BattleScope, RuleDefinition>> { [("fuel", 1)] = (_, _) => { } });
        var error = Assert.Throws<T>(() => registry.CreateScope(id, factory));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(id));
        Assert.Equal(expectedStages, stages);
        Assert.Empty(sent);
        return error;
    }

    private sealed class ProbeBot(List<string> calls, int number, Exception? failure = null) : IBattleBot
    {
        public void Bind(BotContext context)
        {
            calls.Add($"bind {number}");
            if (failure is not null)
                throw failure;
        }

        public void Dispose() => calls.Add($"dispose {number}");
    }
}
