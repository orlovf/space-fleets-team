using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public sealed class RuleProfileCatalog
{
    internal static readonly IComparer<RuleProfileKey> ProfileOrder =
        Comparer<RuleProfileKey>.Create((left, right) =>
        {
            var ids = StringComparer.Ordinal.Compare(left.ProfileId, right.ProfileId);
            return ids != 0 ? ids : left.Version.CompareTo(right.Version);
        });

    private readonly Dictionary<RuleProfileKey, RuleProfile> profiles;

    private RuleProfileCatalog(Dictionary<RuleProfileKey, RuleProfile> profiles)
    {
        this.profiles = profiles;
    }

    public static RuleProfileCatalog Create(IEnumerable<RuleProfile> profiles)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var configured = new Dictionary<RuleProfileKey, RuleProfile>();
        foreach (var profile in profiles)
        {
            if (!IsComplete(profile))
                throw new ArgumentException("A registered profile is incomplete or violates the v1 limits.", nameof(profiles));

            // The registry supplies complete rules. Rule and parameter ordering does not change consent.
            var rules = profile.Rules
                .Select(rule => rule with
                {
                    Parameters = rule.Parameters.OrderBy(parameter => parameter.Name, StringComparer.Ordinal).ToImmutableArray()
                })
                .OrderBy(rule => rule.RuleId, StringComparer.Ordinal)
                .ToImmutableArray();
            var normalized = profile with { Rules = rules };

            if (!configured.TryAdd(normalized.Key, normalized) && configured[normalized.Key] != normalized)
                throw new ArgumentException("One profile key identifies conflicting configurations.", nameof(profiles));
        }

        return new RuleProfileCatalog(configured);
    }

    // Both applications must accept only registered profiles before their keys can be intersected.
    public RuleProfile? SelectCommonProfile(
        ImmutableArray<RuleProfileKey> first,
        ImmutableArray<RuleProfileKey> second)
    {
        if (!AreAcceptedProfilesValid(first) || !AreAcceptedProfilesValid(second))
            return null;

        return first.Intersect(second)
            .Order(ProfileOrder)
            .Select(key => profiles[key])
            .FirstOrDefault();
    }

    public bool AreAcceptedProfilesValid(ImmutableArray<RuleProfileKey> keys) =>
        !keys.IsDefaultOrEmpty && keys.All(profiles.ContainsKey);

    private static bool IsComplete(RuleProfile? profile) =>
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
