using System;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// Only immutable descriptions are shared. Each assembly owns its command factories.
public sealed class BattleRules
{
    public static ImmutableArray<RuleProfile> Profiles { get; } = [MotionCommands.BasicProfile];

    public RuleProfile Profile { get; }
    public MotionCommands Commands { get; }

    private BattleRules(RuleProfile profile, MotionCommands commands)
    {
        Profile = profile;
        Commands = commands;
    }

    private static RuleProfile? Find(RuleProfile profile)
    {
        if (!RuleProfile.IsCompleteForV1(profile))
            return null;

        var canonical = profile.Canonicalize();
        return Profiles.FirstOrDefault(registered => registered == canonical);
    }

    public static bool Supports(RuleProfile profile) => Find(profile) is not null;

    public static BattleRules Build(RuleProfile profile, MotionCommands commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(profile);
        var registered = Find(profile)
            ?? throw new NotSupportedException($"Unsupported battle profile '{profile.Key}'.");
        return new BattleRules(registered, commands);
    }

    internal bool Matches(BattleReady ready)
    {
        if (Profile != ready.Battle.SelectedProfile.Canonicalize())
            return false;

        try
        {
            ready.Settings.Validate();
        }
        catch (ArgumentException)
        {
            return false;
        }

        // The base profile has no fuel tank, even an empty one.
        return ready.Ships.All(ship => ship.Fuel is null);
    }
}
