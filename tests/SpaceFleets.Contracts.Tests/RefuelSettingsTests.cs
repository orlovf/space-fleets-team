using System;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class RefuelSettingsTests
{
    private static readonly RuleParameter Stock = new("stock", "300", "units");
    private static readonly RuleParameter Range = new("range", "100", "distance");
    private static readonly RuleParameter Transfer = new("transfer", "30", "units");
    private static readonly RuleDefinition Rule = new("refuel", 1, [Stock, Range, Transfer]);

    [Fact]
    public void ReadsParametersByNameAndAcceptsEmptyStock()
    {
        Assert.Equal(new RefuelSettings(300, 100, 30), RefuelSettings.Parse(Rule));
        var empty = Rule with { Parameters = [Transfer, Stock with { Value = "0" }, Range] };
        Assert.Equal(new RefuelSettings(0, 100, 30), RefuelSettings.Parse(empty));
    }

    [Fact]
    public void RejectsUnknownRuleOrMissingDuplicateAndExtraParameters()
    {
        Assert.Throws<ArgumentNullException>(() => RefuelSettings.Parse(null!));
        foreach (var invalid in new[]
        {
            Rule with { RuleId = "fuel" },
            Rule with { Version = 2 },
            Rule with { Parameters = default },
            Rule with { Parameters = [Stock, Range] },
            Rule with { Parameters = [null!, Range, Transfer] },
            Rule with { Parameters = [Stock, Range, Range] },
            Rule with { Parameters = [Stock, Range, Transfer, Transfer] }
        })
            Assert.Throws<ArgumentException>(() => RefuelSettings.Parse(invalid));
    }

    [Theory]
    [InlineData(0, "-1", "units")]
    [InlineData(0, "2147483648", "units")]
    [InlineData(0, "300", "distance")]
    [InlineData(1, "0", "distance")]
    [InlineData(1, "1.5", "distance")]
    [InlineData(1, "100", "units")]
    [InlineData(2, "0", "units")]
    [InlineData(2, "30", "rockets")]
    public void EnforcesBoundsAndUnits(int index, string value, string unit)
    {
        var changed = Rule.Parameters[index] with { Value = value, Unit = unit };
        var invalid = Rule with { Parameters = Rule.Parameters.SetItem(index, changed) };
        Assert.Throws<ArgumentException>(() => RefuelSettings.Parse(invalid));
    }
}
