using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleWorldSetupTests
{
    [Fact]
    public void FirstAcceptPinsOptionsAndWorldFollowsBothBindings()
    {
        var original = new BattleSetupOptions(Seed: 42);
        var registry = Registry(original);
        var first = CreateBattle();
        var second = CreateBattle();
        var id = registry.Accept(first);
        registry.SetupOptions = new BattleSetupOptions(600, 400, 1, Seed: 7);
        Assert.Equal(id, registry.Accept(first with { }));
        registry.Accept(second);
        var events = new List<string>();
        var factory = Factory(new WorldSetup(world => events.Add($"world {world.Options.Seed}")),
            new BotCatalog(Bots(), (_, stage) => events.Add(stage.ToString())));

        using var a = Start(registry, first, factory);
        using var b = Start(registry, second, factory);
        var large = a.Resolve(WorldSetup.World);
        var small = b.Resolve(WorldSetup.World);
        Assert.Equal(original, large.Options);
        Assert.Equal(6, large.Ships.Length);
        Assert.Equal(registry.SetupOptions, small.Options);
        Assert.Equal(2, small.Ships.Length);
        Assert.All(small.Ships, ship => Assert.Equal(200, ship.Y));
        Assert.Same(large, a.Resolve(WorldSetup.World));
        Assert.Equal(new[] { "Created", "Bound", "world 42", "Created", "Bound", "world 7" }, events);
        Assert.Equal(BattlePhase.Preparing, registry.GetPhase(id));
    }

    [Fact]
    public async Task ReproductionAndConcurrentBattlesUseIndependentSnapshots()
    {
        var source = CreateBattle();
        var options = new BattleSetupOptions(Seed: 19);
        var factory = Factory(new WorldSetup(), new BotCatalog(Bots()));
        var scopes = await StartTogether(new[] { source, CreateBattle() }, battle =>
            factory.Create(battle, options: options));
        using var a = scopes[0];
        using var b = scopes[1];
        var first = a.Resolve(WorldSetup.World);
        var other = b.Resolve(WorldSetup.World);
        var replay = BattleWorld.Create(source with { }, options with { });
        Assert.Equal(first.Ships.ToArray(), replay.Ships.ToArray());
        Assert.NotSame(first.Ships[0], replay.Ships[0]);
        Assert.Equal(first.Ships.ToArray(), BattleWorld.Create(source, options with { Seed = 20 }).Ships.ToArray());
        Assert.NotEqual(first.BattleId, other.BattleId);
        Assert.Empty(first.Ships.Select(s => s.Id).Intersect(other.Ships.Select(s => s.Id)));
        a.Dispose();
        Assert.Same(other, b.Resolve(WorldSetup.World));
        Assert.Equal(6, other.Ships.Length);
    }

    [Fact]
    public void FuelIsOptionalAndZeroIsDifferentFromUnlimited()
    {
        var battle = CreateBattle();
        var free = battle with { SelectedProfile = battle.SelectedProfile with { Rules = [] } };
        var options = new BattleSetupOptions();
        Assert.All(BattleWorld.Create(free, options).Ships, s => Assert.Null(s.Fuel));
        Assert.All(BattleWorld.Create(battle with { SelectedProfile = Profile("0") }, options).Ships,
            s => Assert.Equal(0, s.Fuel));
    }

    [Fact]
    public void BothFleetsStartWithIndividualMissileCountsIndependentOfFuel()
    {
        var battle = CreateBattle();
        var options = new BattleSetupOptions();
        var missiles = new RuleDefinition("missiles", 1, [new RuleParameter("capacity", "10", "rockets")]);
        var empty = missiles with { Parameters = [new RuleParameter("capacity", "0", "rockets")] };
        var unlimited = BattleWorld.Create(battle, options);
        Assert.All(unlimited.Ships, ship => Assert.Null(ship.Missiles));

        var noFuel = battle.SelectedProfile with { Rules = [missiles] };
        var armed = BattleWorld.Create(battle with { SelectedProfile = noFuel }, options);
        Assert.All(armed.Ships, ship =>
        {
            Assert.Equal(10, ship.Missiles);
            Assert.Null(ship.Fuel);
        });

        var combined = Profile("100");
        var both = combined with { Rules = [empty, .. combined.Rules] };
        var world = BattleWorld.Create(battle with { SelectedProfile = both }, options);
        Assert.All(world.Ships, ship =>
        {
            Assert.Equal(0, ship.Missiles);
            Assert.Equal(100, ship.Fuel);
        });
        Assert.NotEqual(world.Ships[0], world.Ships[0] with { Missiles = null });
    }

    [Theory]
    [InlineData(2, "capacity", "10", "units")]
    [InlineData(1, "cost", "10", "units")]
    [InlineData(1, "capacity", "-1", "units")]
    [InlineData(1, "capacity", "1.5", "units")]
    [InlineData(1, "capacity", "2147483648", "units")]
    public void InvalidFuelProfileIsRejected(int version, string name, string value, string unit)
    {
        var battle = CreateBattle();
        var rule = new RuleDefinition("fuel", version, [new RuleParameter(name, value, unit)]);
        var profile = battle.SelectedProfile with { Rules = [rule] };
        Assert.Throws<ArgumentException>(() =>
            BattleWorld.Create(battle with { SelectedProfile = profile }, new BattleSetupOptions()));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FailedWorldReleasesBoundBotsWithoutPublishingOrCancelling(bool geometry)
    {
        var registry = Registry(geometry ? new BattleSetupOptions(SideInset: 1) : new BattleSetupOptions());
        var battle = CreateBattle();
        if (!geometry)
        {
            var rule = new RuleDefinition("fuel", 1, [new RuleParameter("capacity", "100", "litres")]);
            battle = battle with { SelectedProfile = battle.SelectedProfile with { Rules = [rule] } };
        }
        var bots = new List<LocalTestBot>();
        var catalog = new BotCatalog(new Dictionary<BotRef, Func<IBattleBot>>
        {
            [new BotRef("bot", "v1")] = () =>
            {
                var bot = new LocalTestBot();
                bots.Add(bot);
                return bot;
            }
        }, (_, stage) =>
        {
            if (stage == BotSetupStage.Bound)
                Assert.All(bots, bot => Assert.NotNull(bot.Context));
        });
        var factory = Factory(new WorldSetup(_ => Assert.Fail()), catalog);
        registry.Accept(battle);
        Assert.Throws<ArgumentException>(() => Start(registry, battle, factory));
        Assert.Equal(2, bots.Count);
        Assert.All(bots, bot => Assert.Throws<ObjectDisposedException>(() => bot.Bind(null!)));
        Assert.Equal(BattlePhase.PreparationFailed, registry.GetPhase(battle.BattleId));
        Assert.Throws<InvalidOperationException>(() => registry.CreateScope(battle.BattleId, factory));
    }

    [Fact]
    public void FactoryOverrideCannotReturnAnotherBattleOrConfiguration()
    {
        var battle = CreateBattle();
        var factory = Factory(new WorldSetup(_ => Assert.Fail()), new BotCatalog(Bots()));
        var options = new BattleSetupOptions();
        Assert.Throws<InvalidOperationException>(() => factory.Create(battle,
            s => s.Override(WorldSetup.Factory, () => _ => BattleWorld.Create(CreateBattle(), options))));
        Assert.Throws<InvalidOperationException>(() => factory.Create(battle,
            s => s.Override(WorldSetup.Factory, () => b => BattleWorld.Create(b, options with { Seed = 4 }))));
        Assert.Throws<ArgumentNullException>(() => factory.Create(battle,
            s => s.Override(WorldSetup.Factory, () => _ => null!)));
    }

    [Fact]
    public void MissingInputsAreRejected()
    {
        var options = new BattleSetupOptions();
        var registry = Registry(options);
        Assert.Throws<ArgumentNullException>(() => registry.SetupOptions = null!);
        Assert.Throws<ArgumentNullException>(() => BattleWorld.Create(null!, options));
        Assert.Throws<ArgumentNullException>(() => BattleWorld.Create(CreateBattle(), null!));
        var setup = new WorldSetup();
        using var scope = new BattleScope();
        Assert.Throws<ArgumentNullException>(() => setup.Register(null!, CreateBattle()));
        Assert.Throws<ArgumentNullException>(() => setup.Register(scope, null!));
        setup.Register(scope, CreateBattle());
        Assert.Throws<KeyNotFoundException>(() => scope.Resolve(WorldSetup.World));
    }

    private static BattleInitializer Registry(BattleSetupOptions options) =>
        new(new BattleClock(), new TestSink(_ => Assert.Fail()), options);

    private static BattleScope Start(BattleInitializer registry, BattleCreated battle, BattleScopeFactory factory)
    {
        var id = battle.BattleId;
        registry.Connect(id, battle.Participants[0].PlayerId);
        Assert.Equal(ConnectionResult.Started, registry.Connect(id, battle.Participants[1].PlayerId));
        return registry.CreateScope(id, factory);
    }

    private static Dictionary<BotRef, Func<IBattleBot>> Bots() =>
        new() { [new BotRef("bot", "v1")] = () => new LocalTestBot() };

    private static BattleScopeFactory Factory(WorldSetup world, BotCatalog bots) =>
        new((scope, battle) =>
        {
            world.Register(scope, battle);
            bots.Register(scope, battle);
        }, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>> { [("fuel", 1)] = (_, _) => { } });
}
