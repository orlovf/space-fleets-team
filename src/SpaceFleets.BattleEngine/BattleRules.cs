using System;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal readonly record struct FireContext(IWeapon Weapon, RocketId Id);

// Only immutable descriptions are shared. Each assembly owns its command factories.
public sealed class BattleRules
{
    public static ImmutableArray<RuleProfile> Profiles { get; } = [MotionCommands.BasicProfile];

    public RuleProfile Profile { get; }
    public MotionCommands Commands { get; }

    private readonly ActionPipeline<IMovable> movement;
    private readonly ActionPipeline<FireContext> shots;

    private BattleRules(RuleProfile profile, MotionCommands commands,
        ActionPipeline<IMovable> movement, ActionPipeline<FireContext> shots)
    {
        Profile = profile;
        Commands = commands;
        this.movement = movement;
        this.shots = shots;
    }

    internal ICommand Move(IMovable target, BattleWorldSettings field) =>
        movement.Compose(target, () => Commands.Move(target, field));

    internal ICommand Fire(IWeapon target, RocketId id) =>
        shots.Compose(new FireContext(target, id), () => Commands.Fire(target, id));

    private static RuleProfile? Find(RuleProfile profile)
    {
        if (!RuleProfile.IsCompleteForV1(profile))
            return null;

        var canonical = profile.Canonicalize();
        return Profiles.FirstOrDefault(registered => registered == canonical);
    }

    public static bool Supports(RuleProfile profile) => Find(profile) is not null;

    public static BattleRules Build(RuleProfile profile, MotionCommands commands) =>
        Build(profile, commands, [], []);

    internal static BattleRules Build(RuleProfile profile, MotionCommands commands,
        ActionPart<IMovable>[] movement, ActionPart<FireContext>[] shots)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(profile);
        var registered = Find(profile)
            ?? throw new NotSupportedException($"Unsupported battle profile '{profile.Key}'.");
        return new BattleRules(registered, commands, new(movement), new(shots));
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
