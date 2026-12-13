using System;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.Matchmaking.Tests;

public sealed class MatchSelectionTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SelectsTheSameFullProfileRegardlessOfInputOrder(bool reverse)
    {
        RuleProfile selected = Profile("A", 2, Fuel("5"));
        RuleProfile[] profiles = [Profile("a", 1), Profile("A", 10), selected, Profile("B", 1)];
        var catalog = RuleProfileCatalog.Create(reverse ? profiles.Reverse() : profiles);
        ImmutableArray<RuleProfileKey> keys = profiles.Select(profile => profile.Key).ToImmutableArray();
        ImmutableArray<RuleProfileKey> reversed = keys.Reverse().ToImmutableArray();

        Assert.Equal(selected, catalog.SelectCommonProfile(reverse ? reversed : keys, reverse ? keys : reversed));
    }

    [Fact]
    public void OnlyProfilesAcceptedByBothApplicationsAreEligible()
    {
        RuleProfile firstOnly = Profile("A", 1);
        RuleProfile secondOnly = Profile("B", 1);
        RuleProfile common = Profile("C", 1, Fuel("5"));
        var catalog = RuleProfileCatalog.Create([firstOnly, secondOnly, common]);

        Assert.Equal(common, catalog.SelectCommonProfile(
            [firstOnly.Key, common.Key, common.Key], [secondOnly.Key, common.Key]));
        Assert.Null(catalog.SelectCommonProfile([firstOnly.Key], [secondOnly.Key]));
    }

    [Fact]
    public void DistinctVersionsOfTheSameProfileAreIncompatible()
    {
        RuleProfile first = Profile("basic", 1, Fuel("5"));
        RuleProfile second = Profile("basic", 2, Fuel("5"));
        var catalog = RuleProfileCatalog.Create([first, second]);

        Assert.Null(catalog.SelectCommonProfile([first.Key], [second.Key]));
        Assert.Equal(second, catalog.SelectCommonProfile([second.Key], [second.Key]));
    }

    [Fact]
    public void MatchingOnlySomeParametersDoesNotMakeProfilesCompatible()
    {
        RuleDefinition firstRule = new("fuel", 1,
            [new RuleParameter("capacity", "5", "units"), new RuleParameter("cost", "1", "units")]);
        RuleDefinition secondRule = firstRule with
        {
            Parameters = [new RuleParameter("capacity", "5", "units"), new RuleParameter("cost", "2", "units")]
        };
        RuleProfile first = Profile("economy", 1, firstRule);
        RuleProfile second = Profile("standard", 1, secondRule);
        var catalog = RuleProfileCatalog.Create([first, second]);

        Assert.Null(catalog.SelectCommonProfile([first.Key], [second.Key]));
        Assert.Throws<ArgumentException>(() => RuleProfileCatalog.Create([first, second with { Key = first.Key }]));
    }

    [Fact]
    public void InvalidAcceptedProfilesPreventSelectionEvenWhenACommonKeyExists()
    {
        RuleProfile basic = Profile("basic", 1);
        var catalog = RuleProfileCatalog.Create([basic]);
        var unknown = new RuleProfileKey("basic", 2);

        Assert.True(catalog.AreAcceptedProfilesValid([basic.Key]));
        Assert.False(catalog.AreAcceptedProfilesValid([unknown]));
        Assert.Null(catalog.SelectCommonProfile([], [basic.Key]));
        Assert.Null(catalog.SelectCommonProfile([basic.Key], default));
        Assert.Null(catalog.SelectCommonProfile([basic.Key], [basic.Key, unknown]));
    }

    [Fact]
    public void TheSameKeyCanBeRegisteredAgainWithReorderedRulesAndParameters()
    {
        RuleDefinition fuel = new("fuel", 1,
            [new RuleParameter("capacity", "5", "units"), new RuleParameter("cost", "1", "units")]);
        RuleDefinition missiles = new("missiles", 1, []);
        RuleProfile ordered = Profile("complete", 1, fuel, missiles);
        RuleProfile reversed = Profile("complete", 1, missiles,
            fuel with { Parameters = fuel.Parameters.Reverse().ToImmutableArray() });

        var catalog = RuleProfileCatalog.Create([reversed, ordered]);

        Assert.Equal(ordered, catalog.SelectCommonProfile([ordered.Key], [ordered.Key]));
    }

    [Fact]
    public void RejectsIncompleteProfilesAndProfilesOutsideV1Limits()
    {
        RuleProfile basic = Profile("basic", 1);
        RuleProfile[] invalid =
        [
            null!,
            basic with { Key = new RuleProfileKey(" ", 1) },
            basic with { Key = new RuleProfileKey("basic", 0) },
            basic with { FleetCount = 1 },
            basic with { MaxTicks = 1199 },
            basic with { Rules = default },
            basic with { Rules = [Fuel("5"), Fuel("10")] },
        ];

        Assert.Throws<ArgumentNullException>(() => RuleProfileCatalog.Create(null!));
        Assert.All(invalid, profile => Assert.Throws<ArgumentException>(() => RuleProfileCatalog.Create([profile])));
    }

    [Fact]
    public void RejectsIncompleteRulesAndDuplicateParameterNames()
    {
        RuleDefinition fuel = Fuel("5");
        RuleDefinition[] invalid =
        [
            null!,
            fuel with { RuleId = " " },
            fuel with { Version = 0 },
            fuel with { Parameters = default },
            fuel with { Parameters = [null!] },
            fuel with { Parameters = [new RuleParameter(" ", "5", "units")] },
            fuel with { Parameters = [new RuleParameter("capacity", " ", "units")] },
            fuel with { Parameters = [new RuleParameter("capacity", "5", " ")] },
            fuel with { Parameters = [new RuleParameter("capacity", "5", "units"), new RuleParameter("capacity", "10", "units")] },
        ];

        Assert.All(invalid, rule => Assert.Throws<ArgumentException>(
            () => RuleProfileCatalog.Create([Profile("basic", 1, rule)])));
    }

    private static RuleProfile Profile(string id, int version, params RuleDefinition[] rules) =>
        new(new RuleProfileKey(id, version), 2, 1200, rules.ToImmutableArray());

    private static RuleDefinition Fuel(string capacity) =>
        new("fuel", 1, [new RuleParameter("capacity", capacity, "units")]);
}
