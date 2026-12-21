using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using SpaceFleets.Contracts;
using Xunit;
using static SpaceFleets.BattleInit.Tests.BattleTestData;

namespace SpaceFleets.BattleInit.Tests;

public sealed class BattleScopeOwnershipTests
{
    private static readonly Key<Resource> Service = new("service");

    [Fact]
    public void ConflictingRegistrationLeavesFirstScopeUsable()
    {
        var shared = new Resource();
        var factory = Factory(() => shared);
        using (var first = factory.Create(CreateBattle()))
        {
            Assert.Throws<InvalidOperationException>(() => factory.Create(CreateBattle()));
            Assert.Same(shared, first.Resolve(Service));
            Assert.Equal(0, shared.Disposals);
        }
        Assert.Equal(1, shared.Disposals);
    }

    [Fact]
    public void ResourceCannotBeReclaimedDuringOrAfterDisposal()
    {
        var shared = new Resource();
        var factory = Factory(() => shared);
        shared.OnDispose = () => Assert.Throws<InvalidOperationException>(() => factory.Create(CreateBattle()));
        factory.Create(CreateBattle()).Dispose();
        Assert.Throws<InvalidOperationException>(() => factory.Create(CreateBattle()));
        Assert.Equal(1, shared.Disposals);
    }

    [Fact]
    public void FailedSetupRollsBackOnlyItsOwnResources()
    {
        var shared = new Resource();
        var local = new Resource();
        var factory = Factory(() => shared);
        using var first = factory.Create(CreateBattle());
        Assert.Throws<InvalidOperationException>(() => factory.Create(CreateBattle(), scope =>
        {
            scope.Own(local);
            scope.Own(shared);
            throw new InvalidOperationException("Later setup failure");
        }));
        Assert.Equal(1, local.Disposals);
        Assert.Equal(0, first.Resolve(Service).Disposals);
    }

    [Fact]
    public async Task ConcurrentScopesHaveExactlyOneOwner()
    {
        var shared = new Resource();
        var factory = Factory(() => shared);
        var battles = Enumerable.Range(0, 8).Select(_ => CreateBattle()).ToArray();
        var results = await StartTogether(battles, battle =>
        {
            try
            {
                return factory.Create(battle);
            }
            catch (InvalidOperationException)
            {
                return null;
            }
        });
        using (var winner = Assert.Single(results.OfType<BattleScope>()))
        {
            Assert.Same(shared, winner.Resolve(Service));
            Assert.Equal(0, shared.Disposals);
        }
        Assert.Equal(1, shared.Disposals);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FactoryDoesNotRetainReleasedResources(bool rollback)
    {
        var factory = Factory(() => new Resource());
        var reference = CreateAndRelease(factory, rollback);
        GC.Collect();
        Assert.False(reference.IsAlive);
        GC.KeepAlive(factory);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference CreateAndRelease(BattleScopeFactory factory, bool rollback)
    {
        if (!rollback)
        {
            using var scope = factory.Create(CreateBattle());
            return new WeakReference(scope.Resolve(Service));
        }

        WeakReference? reference = null;
        Assert.Throws<FormatException>(() => factory.Create(CreateBattle(), scope =>
        {
            reference = new WeakReference(scope.Resolve(Service));
            throw new FormatException();
        }));
        return reference!;
    }

    private static BattleScopeFactory Factory(Func<Resource> create) =>
        new((scope, _) => scope.Register(Service, create),
            new Dictionary<(string, int), Action<BattleScope, RuleDefinition>> { [("fuel", 1)] = (_, _) => { } });

    private sealed class Resource : IDisposable
    {
        public int Disposals;
        public Action? OnDispose { get; set; }

        public void Dispose()
        {
            Interlocked.Increment(ref Disposals);
            OnDispose?.Invoke();
        }
    }
}
