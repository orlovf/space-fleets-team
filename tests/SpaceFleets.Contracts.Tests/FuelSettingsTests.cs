using System;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class FuelSettingsTests
{
    private static readonly RuleParameter Capacity = new("capacity", "100", "units");
    private static readonly RuleParameter Cost = new("cost", "1", "units");
    private static readonly RuleDefinition Fuel = new("fuel", 1, [Capacity, Cost]);

    [Fact]
    public void PreparationNeedsOnlyCapacityButExecutionRequiresBothParameters()
    {
        var legacy = Fuel with { Parameters = [Capacity] };
        Assert.Equal(100, FuelSettings.ReadCapacity(legacy));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(legacy));
        Assert.Equal(new FuelSettings(100, 1), FuelSettings.Parse(Fuel));
        var reversed = Fuel with { Parameters = [Cost with { Value = "2147483647" }, Capacity with { Value = "0" }] };
        Assert.Equal(new FuelSettings(0, int.MaxValue), FuelSettings.Parse(reversed));
    }

    [Fact]
    public void InvalidRuleShapeCannotEnableFuel()
    {
        Assert.Throws<ArgumentNullException>(() => FuelSettings.Parse(null!));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(Fuel with { RuleId = "other" }));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(Fuel with { Version = 2 }));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(Fuel with { Parameters = default }));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(Fuel with { Parameters = [null!, Cost] }));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(Fuel with { Parameters = [Capacity, Capacity] }));
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(Fuel with { Parameters = [Capacity, Cost, Cost] }));
    }

    [Theory]
    [InlineData("0", "units")]
    [InlineData("-1", "units")]
    [InlineData("+1", "units")]
    [InlineData(" 1", "units")]
    [InlineData("1.5", "units")]
    [InlineData("2147483648", "units")]
    [InlineData("1", "litres")]
    public void CostMustBePositiveWholeUnits(string value, string unit)
    {
        var rule = Fuel with { Parameters = [Capacity, Cost with { Value = value, Unit = unit }] };
        Assert.Throws<ArgumentException>(() => FuelSettings.Parse(rule));
    }
}
