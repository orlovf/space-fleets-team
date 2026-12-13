using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public sealed record RuleProfile(RuleProfileKey Key, int FleetCount, int MaxTicks, ImmutableArray<RuleDefinition> Rules)
{
    public bool Equals(RuleProfile? other) =>
        other is not null &&
        Key == other.Key &&
        FleetCount == other.FleetCount &&
        MaxTicks == other.MaxTicks &&
        Rules.ContentEquals(other.Rules);

    public override int GetHashCode() =>
        HashCode.Combine(Key, FleetCount, MaxTicks, Rules.GetContentHashCode());
}
