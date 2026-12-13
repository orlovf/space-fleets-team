using System;
using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

public sealed record RuleDefinition(string RuleId, int Version, ImmutableArray<RuleParameter> Parameters)
{
    public bool Equals(RuleDefinition? other) =>
        other is not null &&
        RuleId == other.RuleId &&
        Version == other.Version &&
        Parameters.ContentEquals(other.Parameters);

    public override int GetHashCode() =>
        HashCode.Combine(RuleId, Version, Parameters.GetContentHashCode());
}
