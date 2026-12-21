using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleBotTests
{
    private static readonly BotRef V1 = new("bot", "v1");
    private static readonly BotRef V2 = new("bot", "v2");

    [Fact]
    public void StartedBattleUsesPinnedConstructorsAndBindsBothSidesBeforeReturning()
    {
        var original = CreateBattle();
        var battle = original with
        {
            Participants = [original.Participants[0] with { Bot = V2 }, original.Participants[1]]
        };
        var first = new LocalTestBot();
        var second = new LocalTestBot();
        var entries = new Dictionary<BotRef, Func<IBattleBot>> { [V1] = () => second, [V2] = () => first };
        var stages = new List<BotSetupStage>();
        var catalog = new BotCatalog(entries, (id, stage) =>
        {
            Assert.Equal(battle.BattleId, id);
            Assert.Equal(stage == BotSetupStage.Bound, first.Context is not null);
            Assert.Equal(stage == BotSetupStage.Bound, second.Context is not null);
            stages.Add(stage);
        });
        entries.Clear();
        var registry = new BattleInitializer(new BattleClock(), new TestSink(_ => Assert.Fail()));
        var id = registry.Accept(battle);
        registry.Connect(id, battle.Participants[1].PlayerId);
        Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[0].PlayerId));

        using (var scope = registry.CreateScope(id, Factory(catalog)))
        {
            var bindings = scope.Resolve(BotCatalog.Bindings);
            Assert.Equal(bindings, scope.Resolve(BotCatalog.Bindings));
            Assert.Equal(new[] { BotSetupStage.Created, BotSetupStage.Bound }, stages);
            Assert.Equal(2, bindings.Length);
            Assert.Same(first, bindings[0].Bot);
            Assert.Same(second, bindings[1].Bot);
            for (var i = 0; i < bindings.Length; i++)
            {
                var participant = battle.Participants[i];
                var context = bindings[i].Context;
                Assert.Same(context, Assert.IsType<LocalTestBot>(bindings[i].Bot).Context);
                Assert.Equal(id, context.BattleId);
                Assert.Equal(participant.PlayerId, context.PlayerId);
                Assert.Equal(participant.FleetId, context.FleetId);
                Assert.Equal(participant.Bot, context.Bot);
                Assert.Equal(OrderRejection.ForeignFleet, context.ProbeOrder(battle.Participants[1 - i].FleetId));
                Assert.Equal(OrderRejection.Closed, context.ProbeOrder(participant.FleetId));
            }
            Assert.Throws<InvalidOperationException>(() => first.Bind(bindings[1].Context));
            Assert.Same(bindings[0].Context, first.Context);
        }
        Assert.Null(first.Context);
        Assert.Null(second.Context);
    }

    [Fact]
    public async Task SameReferenceProducesFourIndependentBotsInConcurrentBattles()
    {
        var catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>> { [V1] = () => new LocalTestBot() });
        var factory = Factory(catalog);
        var battles = new[] { CreateBattle(), CreateBattle() };
        var scopes = await StartTogether(battles, battle => factory.Create(battle));
        using var a = scopes[0];
        using var b = scopes[1];
        var left = a.Resolve(BotCatalog.Bindings);
        var right = b.Resolve(BotCatalog.Bindings);
        var instances = new HashSet<IBattleBot>(ReferenceEqualityComparer.Instance);
        foreach (var binding in left.AddRange(right))
            Assert.True(instances.Add(binding.Bot));

        Assert.Equal(battles[0].BattleId, left[0].Context.BattleId);
        Assert.Equal(battles[1].BattleId, right[0].Context.BattleId);
        a.Dispose();
        Assert.Throws<ObjectDisposedException>(() => left[0].Bot.Bind(left[0].Context));
        foreach (var binding in right)
            Assert.Same(binding.Context, Assert.IsType<LocalTestBot>(binding.Bot).Context);
    }

    [Theory]
    [InlineData("unknown", "v1")]
    [InlineData("Bot", "v1")]
    [InlineData("bot", "V1")]
    [InlineData("bot", "v3")]
    public void UnknownReferenceCannotFallBackToAnotherBotOrVersion(string id, string version)
    {
        var catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [V1] = () => new LocalTestBot(),
            [V2] = () => new LocalTestBot()
        });
        var battle = CreateBattle();
        var missing = battle.Participants[0] with { Bot = new BotRef(id, version) };
        Assert.Throws<NotSupportedException>(() => Factory(catalog).Create(battle with
        {
            Participants = [missing, battle.Participants[1]]
        }));
    }

    [Fact]
    public void LocalFactoryOverrideReceivesPinnedReferencesAndCannotAffectOtherScopes()
    {
        var factory = Factory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>()));
        var requested = new List<BotRef>();
        using var scope = factory.Create(CreateBattle(), s => s.Override(BotCatalog.Factory, () => reference =>
        {
            requested.Add(reference);
            return new LocalTestBot();
        }));
        Assert.Equal(new[] { V1, V1 }, requested);
        Assert.Throws<NotSupportedException>(() => factory.Create(CreateBattle()));
    }

    [Fact]
    public void CrossBattleReuseRollsBackOnlyTheNewBot()
    {
        var shared = new LocalTestBot();
        var local = new LocalTestBot();
        var bots = new Queue<IBattleBot>([shared, new LocalTestBot(), local, shared]);
        var factory = Factory(new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>> { [V1] = bots.Dequeue }));
        using var first = factory.Create(CreateBattle());
        var context = first.Resolve(BotCatalog.Bindings)[0].Context;
        Assert.Throws<InvalidOperationException>(() => factory.Create(CreateBattle()));
        Assert.Same(context, shared.Context);
        Assert.Throws<ObjectDisposedException>(() => local.Bind(context));
    }

    [Fact]
    public void InvalidInputsFailBeforeBinding()
    {
        Assert.Throws<ArgumentNullException>(() => new BotCatalog(null!));
        Assert.Throws<ArgumentNullException>(() =>
            new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>> { [V1] = null! }));
        var catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>());
        using var scope = new BattleScope();
        Assert.Throws<ArgumentNullException>(() => catalog.Register(null!, CreateBattle()));
        Assert.Throws<ArgumentNullException>(() => catalog.Register(scope, null!));
        var battle = CreateBattle();
        var other = battle.Participants[1] with { FleetId = battle.Participants[0].FleetId };
        Assert.Throws<ArgumentException>(() =>
            catalog.Register(scope, battle with { Participants = [battle.Participants[0], other] }));
        using var bot = new LocalTestBot();
        Assert.Throws<ArgumentNullException>(() => bot.Bind(null!));
    }

    private static BattleScopeFactory Factory(BotCatalog catalog) =>
        new(catalog.Register, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>
        {
            [("fuel", 1)] = (_, _) => { }
        });
}
