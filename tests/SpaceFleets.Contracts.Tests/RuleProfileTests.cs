using System.Collections.Immutable;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class RuleProfileTests
{
    [Fact]
    public void CompleteProfileSnapshotsHaveStructuralEqualityAndMatchingHashes()
    {
        var key = new RuleProfileKey("basic", 1);
        var first = new RuleProfile(key, 2, 1200, [Fuel("5")]);
        var copy = new RuleProfile(key, 2, 1200, [Fuel("5")]);

        Assert.Equal(first, copy);
        Assert.Equal(first.GetHashCode(), copy.GetHashCode());
        Assert.False(first.Equals(null));
        Assert.NotEqual(first, first with { Key = new RuleProfileKey("basic", 2) });
        Assert.NotEqual(first, first with { FleetCount = 3 });
        Assert.NotEqual(first, first with { MaxTicks = 1199 });
        Assert.NotEqual(first, first with { Rules = [Fuel("6")] });
    }

    [Fact]
    public void RuleEqualityIncludesIdentityVersionAndParameterValues()
    {
        RuleDefinition fuel = Fuel("5");

        Assert.False(fuel.Equals(null));
        Assert.NotEqual(fuel, fuel with { RuleId = "Fuel" });
        Assert.NotEqual(fuel, fuel with { Version = 2 });
        Assert.NotEqual(fuel, Fuel("6"));
        Assert.NotEqual(fuel, fuel with { Parameters = [new RuleParameter("capacity", "5", "litres")] });
    }

    [Fact]
    public void AnUninitializedCollectionDiffersFromAnExplicitlyEmptyCollection()
    {
        var incomplete = new RuleProfile(new RuleProfileKey("basic", 1), 2, 1200, default);
        var otherIncomplete = incomplete with { Rules = default };
        var empty = incomplete with { Rules = ImmutableArray<RuleDefinition>.Empty };

        Assert.Equal(incomplete, otherIncomplete);
        Assert.Equal(incomplete.GetHashCode(), otherIncomplete.GetHashCode());
        Assert.NotEqual(incomplete, empty);
    }

    private static RuleDefinition Fuel(string capacity) =>
        new("fuel", 1, [new RuleParameter("capacity", capacity, "units")]);
}
