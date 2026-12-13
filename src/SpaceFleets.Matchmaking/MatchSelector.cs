using System.Collections.Generic;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.Matchmaking;

public static class MatchSelector
{
    // The caller supplies searching applications with unique IDs.
    public static (ApplicationSnapshot First, ApplicationSnapshot Second, RuleProfile Profile)? Select(
        IEnumerable<ApplicationSnapshot> searching,
        IReadOnlySet<(ApplicationId First, ApplicationId Second)> excluded,
        IMatchHistory history,
        RuleProfileCatalog profiles)
    {
        var ordered = searching.OrderBy(application => application.SubmittedAt)
            .ThenBy(application => application.ApplicationId.Value)
            .ToArray();

        for (var firstIndex = 0; firstIndex < ordered.Length; firstIndex++)
        {
            var first = ordered[firstIndex];
            (ApplicationSnapshot First, ApplicationSnapshot Second, RuleProfile Profile)? best = null;
            var bestCount = 0;

            for (var secondIndex = firstIndex + 1; secondIndex < ordered.Length; secondIndex++)
            {
                var second = ordered[secondIndex];
                if (first.PlayerId == second.PlayerId ||
                    excluded.Contains((first.ApplicationId, second.ApplicationId)) ||
                    excluded.Contains((second.ApplicationId, first.ApplicationId)))
                    continue;

                var profile = profiles.SelectCommonProfile(first.AcceptedProfiles, second.AcceptedProfiles);
                if (profile is null)
                    continue;

                var completed = history.CountCompletedBattles(first.PlayerId, second.PlayerId);
                // At equal history counts, keep the earlier application in the sorted order.
                if (best is null || completed < bestCount)
                {
                    best = (first, second, profile);
                    bestCount = completed;
                }
            }

            if (best is not null)
                return best;
        }

        return null;
    }
}
