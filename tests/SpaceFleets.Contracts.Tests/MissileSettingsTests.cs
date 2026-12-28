using System;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class MissileSettingsTests
{
    private static readonly RuleParameter Capacity = new("capacity", "10", "rockets");
    private static readonly RuleDefinition Missiles = new("missiles", 1, [Capacity]);

    [Fact]
    public void OnlyOneCapacityInRocketsIsAccepted()
    {
        Assert.Equal(new MissileSettings(10), MissileSettings.Parse(Missiles));
        Assert.Throws<ArgumentNullException>(() => MissileSettings.Parse(null!));
        foreach (var invalid in new[]
        {
            Missiles with { RuleId = "fuel" },
            Missiles with { Version = 2 },
            Missiles with { Parameters = default },
            Missiles with { Parameters = [] },
            Missiles with { Parameters = [null!] },
            Missiles with { Parameters = [Capacity, new RuleParameter("cost", "1", "rockets")] },
            Missiles with { Parameters = [Capacity with { Name = "count" }] },
            Missiles with { Parameters = [Capacity with { Unit = "units" }] }
        })
            Assert.Throws<ArgumentException>(() => MissileSettings.Parse(invalid));
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("+1")]
    [InlineData(" 1")]
    [InlineData("1.5")]
    [InlineData("2147483648")]
    public void CapacityMustBeAnUnsignedDecimalWithinInt32(string value)
    {
        var invalid = Missiles with { Parameters = [Capacity with { Value = value }] };
        Assert.Throws<ArgumentException>(() => MissileSettings.Parse(invalid));
    }
}
