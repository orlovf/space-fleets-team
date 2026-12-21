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
            if (!RuleProfile.IsCompleteForV1(profile))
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
}
