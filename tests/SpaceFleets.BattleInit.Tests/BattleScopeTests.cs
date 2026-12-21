using System;
using System.Collections.Generic;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleScopeTests
{
    private static readonly Key<Resource> Service = new("service");

    [Fact]
    public void KeysUseTypeAndNameAndResolutionClosesRegistrations()
    {
        using var scope = new BattleScope();
        var number = new Key<int>("value");
        var text = new Key<string>("value");
        Assert.Throws<KeyNotFoundException>(() => scope.Resolve(number));
        Assert.Throws<InvalidOperationException>(() => scope.Override(number, () => 1));
        scope.Register(number, () => 2);
        Assert.Throws<InvalidOperationException>(() => scope.Register(number, () => 3));
        scope.Register(text, () => scope.Resolve(number).ToString());
        scope.Override(number, () => 4);
        Assert.Equal("4", scope.Resolve(new Key<string>("value")));
        Assert.Equal(4, scope.Resolve(number));
        Assert.Throws<InvalidOperationException>(() => scope.Register(Service, () => new Resource()));
        Assert.Throws<InvalidOperationException>(() => scope.Override(number, () => 5));
    }

    [Fact]
    public void RejectsInvalidFactoriesAndCyclicDependencies()
    {
        using var scope = new BattleScope();
        Assert.Throws<ArgumentNullException>(() => scope.Register<int>(null!, () => 1));
        Assert.Throws<ArgumentException>(() => scope.Register(new Key<int>(" "), () => 1));
        Assert.Throws<ArgumentNullException>(() => scope.Register(Service, null!));
        Assert.Throws<ArgumentNullException>(() => scope.Resolve<Resource>(null!));
        scope.Register(Service, () => scope.Resolve(Service));
        Assert.Throws<InvalidOperationException>(() => scope.Resolve(Service));
    }

    [Fact]
    public void ResourcesAreScopedAndDisposedOnceInReverseCreationOrder()
    {
        var order = new List<string>();
        var alias = new Key<Resource>("alias");
        var outer = new Key<Resource>("outer");
        var factory = Factory((scope, _) =>
        {
            scope.Register(outer, () =>
            {
                scope.Resolve(Service);
                return new Resource(() => order.Add("outer"));
            });
            scope.Register(Service, () => new Resource(() => order.Add("inner")));
            scope.Register(alias, () => scope.Resolve(Service));
        });

        var first = factory.Create(CreateBattle());
        using var second = factory.Create(CreateBattle());
        Assert.Same(first.Resolve(Service), first.Resolve(alias));
        Assert.NotSame(first.Resolve(Service), second.Resolve(Service));
        var owned = first.Own(new Resource(() => order.Add("last")));
        first.Dispose();
        first.Dispose();
        Assert.Equal(new[] { "last", "outer", "inner" }, order);
        Assert.False(second.Resolve(Service).Disposed);
        Assert.True(owned.Disposed);
        Assert.Throws<ObjectDisposedException>(() => first.Resolve(Service));
        Assert.Throws<ObjectDisposedException>(() => first.Own(owned));
        Assert.Throws<ObjectDisposedException>(() => first.Register(Service, () => new Resource()));
    }

    [Fact]
    public void OnlyFinalFactoriesRunAndAnEmptyScopeIsSealed()
    {
        var empty = Factory((_, _) => { });
        using var scope = empty.Create(CreateBattle());
        Assert.Throws<InvalidOperationException>(() => scope.Register(Service, () => new Resource()));

        var factory = Factory((s, _) => s.Register(Service, () => throw new InvalidOperationException()));
        using var custom = factory.Create(CreateBattle(), s => s.Override(Service, () => new Resource()));
        Assert.Same(custom.Resolve(Service), custom.Resolve(Service));
    }

    [Fact]
    public void UnsupportedVersionAndMalformedProfileAreRejected()
    {
        var battle = CreateBattle();
        var factory = Factory((_, _) => { });
        var profile = battle.SelectedProfile;
        var unsupported = profile with { Rules = [profile.Rules[0] with { Version = 2 }] };
        Assert.Throws<NotSupportedException>(() => factory.Create(battle with { SelectedProfile = unsupported }));
        Assert.Throws<ArgumentException>(() => factory.Create(battle with { SelectedProfile = profile with { Rules = default } }));
        Assert.Throws<ArgumentNullException>(() => factory.Create(null!));
        Assert.Throws<ArgumentNullException>(() => new BattleScopeFactory(null!, Rules()));
        Assert.Throws<ArgumentNullException>(() => new BattleScopeFactory((_, _) => { }, null!));
    }

    [Fact]
    public void FactorySnapshotsRuleRegistrationsAndRejectsConflicts()
    {
        var rules = Rules();
        var factory = new BattleScopeFactory((s, _) => s.Register(Service, () => new Resource()), rules);
        rules.Clear();
        using var scope = factory.Create(CreateBattle());
        Assert.False(scope.Resolve(Service).Disposed);
        Assert.Throws<InvalidOperationException>(() =>
            factory.Create(CreateBattle(), s => s.Register(Service, () => new Resource())));
    }

    [Fact]
    public void CompetingRuleOverridesCannotSilentlyDisableOneAnother()
    {
        var battle = CreateBattle();
        var profile = battle.SelectedProfile with
        {
            Rules = [new RuleDefinition("fuel", 1, []), new RuleDefinition("speed", 1, [])]
        };
        var rules = Rules();
        rules[("fuel", 1)] = rules[("speed", 1)] = (s, _) => s.Override(Service, () => new Resource());
        var factory = new BattleScopeFactory((s, _) => s.Register(Service, () => new Resource()), rules);
        Assert.Throws<InvalidOperationException>(() => factory.Create(battle with { SelectedProfile = profile }));
    }

    [Fact]
    public void PartialInitializationReleasesCreatedServicesAndPreservesFailure()
    {
        var resource = new Resource();
        var factory = Factory((scope, _) =>
        {
            scope.Register(Service, () => resource);
            scope.Register(new Key<Resource>("invalid"), () =>
            {
                scope.Resolve(Service);
                return null!;
            });
        });
        Assert.Throws<ArgumentNullException>(() => factory.Create(CreateBattle()));
        Assert.True(resource.Disposed);
    }

    [Fact]
    public void CleanupContinuesAfterErrorsAndReportsTheSetupErrorToo()
    {
        var resource = new Resource();
        var factory = Factory((scope, _) =>
        {
            scope.Own(resource);
            scope.Own(new Resource(() => throw new FormatException()));
            throw new InvalidOperationException();
        });
        var errors = Assert.Throws<AggregateException>(() => factory.Create(CreateBattle())).Flatten();
        Assert.Collection(errors.InnerExceptions,
            e => Assert.IsType<InvalidOperationException>(e),
            e => Assert.IsType<FormatException>(e));
        Assert.True(resource.Disposed);
    }

    private static BattleScopeFactory Factory(Action<BattleScope, BattleCreated> defaults) =>
        new(defaults, Rules());

    private static Dictionary<(string, int), Action<BattleScope, RuleDefinition>> Rules() =>
        new() { [("fuel", 1)] = (_, _) => { } };

    private sealed class Resource(Action? onDispose = null) : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose()
        {
            Disposed = true;
            onDispose?.Invoke();
        }
    }
}
