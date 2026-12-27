using System;
using System.Collections.Immutable;
using System.Linq;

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

    // For complete profiles only. Consent ignores ordering, never parameter text or units.
    public RuleProfile Canonicalize() => this with
    {
        Rules = Rules.OrderBy(rule => rule.RuleId, StringComparer.Ordinal)
            .Select(rule => rule with
            {
                Parameters = rule.Parameters.OrderBy(parameter => parameter.Name, StringComparer.Ordinal).ToImmutableArray()
            }).ToImmutableArray()
    };

    public static bool IsCompleteForV1(RuleProfile? profile) =>
        profile is not null &&
        !string.IsNullOrWhiteSpace(profile.Key.ProfileId) &&
        profile.Key.Version > 0 &&
        profile.FleetCount == 2 &&
        profile.MaxTicks == 1200 &&
        !profile.Rules.IsDefault &&
        profile.Rules.All(IsComplete) &&
        profile.Rules.Select(rule => rule.RuleId).Distinct(StringComparer.Ordinal).Count() == profile.Rules.Length;

    private static bool IsComplete(RuleDefinition? rule) =>
        rule is not null &&
        !string.IsNullOrWhiteSpace(rule.RuleId) &&
        rule.Version > 0 &&
        !rule.Parameters.IsDefault &&
        rule.Parameters.All(parameter =>
            parameter is not null &&
            !string.IsNullOrWhiteSpace(parameter.Name) &&
            !string.IsNullOrWhiteSpace(parameter.Value) &&
            !string.IsNullOrWhiteSpace(parameter.Unit)) &&
        rule.Parameters.Select(parameter => parameter.Name).Distinct(StringComparer.Ordinal).Count() == rule.Parameters.Length;
}
