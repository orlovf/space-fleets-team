using System;
using System.Globalization;

namespace SpaceFleets.Contracts;

public sealed record RefuelSettings(int Stock, int Range, int Transfer)
{
    public static RefuelSettings Parse(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.RuleId != "refuel" || rule.Version != 1 || rule.Parameters.AsSpan().Length != 3)
            throw new ArgumentException("Expected refuel v1 with stock, range and transfer.", nameof(rule));

        return new RefuelSettings(Read(rule, "stock", "units", 0), Read(rule, "range", "distance", 1),
            Read(rule, "transfer", "units", 1));
    }

    private static int Read(RuleDefinition rule, string name, string unit, int minimum)
    {
        foreach (var parameter in rule.Parameters)
        {
            if (parameter?.Name == name && parameter.Unit == unit &&
                int.TryParse(parameter.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var value) &&
                value >= minimum)
                return value;
        }
        throw new ArgumentException($"Expected {name} in {unit} with a minimum of {minimum}.", nameof(rule));
    }
}
