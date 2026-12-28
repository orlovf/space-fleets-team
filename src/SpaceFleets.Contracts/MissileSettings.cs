using System;
using System.Globalization;

namespace SpaceFleets.Contracts;

public sealed record MissileSettings(int Capacity)
{
    public static MissileSettings Parse(RuleDefinition rule)
    {
        ArgumentNullException.ThrowIfNull(rule);
        if (rule.RuleId != "missiles" || rule.Version != 1)
            throw new ArgumentException("Expected missiles v1.", nameof(rule));

        if (rule.Parameters.AsSpan() is not [{ Name: "capacity", Unit: "rockets" } capacity] ||
            !int.TryParse(capacity.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var rockets))
            throw new ArgumentException("Expected a nonnegative missile capacity in rockets.", nameof(rule));
        return new MissileSettings(rockets);
    }
}
