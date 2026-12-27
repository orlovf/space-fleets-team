using System;
using System.Globalization;

namespace SpaceFleets.Contracts;

public sealed record FuelSettings(int Capacity, int Cost)
{
    // F-03 can prepare a world for inspection with only the initial capacity.
    public static int ReadCapacity(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.RuleId != "fuel" || rule.Version != 1)
            throw new ArgumentException("Expected fuel v1.", nameof(rule));
        return ReadUnits(rule, "capacity");
    }

    public static FuelSettings Parse(RuleDefinition rule)
    {
        var capacity = ReadCapacity(rule);
        if (rule.Parameters.Length != 2)
            throw new ArgumentException("Expected fuel capacity and cost only.", nameof(rule));
        var cost = ReadUnits(rule, "cost");
        if (cost == 0)
            throw new ArgumentException("Expected a positive fuel cost.", nameof(rule));
        return new FuelSettings(capacity, cost);
    }

    private static int ReadUnits(RuleDefinition rule, string name)
    {
        foreach (var parameter in rule.Parameters.AsSpan())
        {
            if (parameter?.Name == name && parameter.Unit == "units" &&
                int.TryParse(parameter.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var units))
                return units;
        }
        throw new ArgumentException($"Expected a nonnegative fuel {name} in units.", nameof(rule));
    }
}
