using System;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal readonly record struct FireContext(IWeapon Weapon, RocketId Id);

// Only immutable descriptions are shared. Each assembly owns its command factories.
public sealed class BattleRules
{
    public static RuleProfile FuelProfile { get; } = new(new RuleProfileKey("extended-fuel", 1), 2, 1200,
        [new RuleDefinition("fuel", 1, [new RuleParameter("capacity", "100", "units"), new RuleParameter("cost", "1", "units")])]);
    public static ImmutableArray<RuleProfile> Profiles { get; } = [MotionCommands.BasicProfile, FuelProfile];

    public RuleProfile Profile { get; }
    public MotionCommands Commands { get; }

    private readonly ActionPipeline<ShipMotionAdapter> movement;
    private readonly int? initialFuel;
    private readonly ActionPipeline<FireContext> shots;

    private BattleRules(RuleProfile profile, MotionCommands commands,
        ActionPipeline<ShipMotionAdapter> movement, ActionPipeline<FireContext> shots, int? initialFuel)
    {
        Profile = profile;
        Commands = commands;
        this.movement = movement;
        this.shots = shots;
        this.initialFuel = initialFuel;
    }

    internal ICommand Move(ShipMotionAdapter target, BattleWorldSettings field) =>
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

    public static BattleRules Build(RuleProfile profile, MotionCommands commands, FuelSettings? fuel = null) =>
        Build(profile, commands, [], [], fuel);

    internal static BattleRules Build(RuleProfile profile, MotionCommands commands,
        ActionPart<ShipMotionAdapter>[] movement, ActionPart<FireContext>[] shots, FuelSettings? fuel = null)
    {
        ArgumentNullException.ThrowIfNull(commands);
        ArgumentNullException.ThrowIfNull(profile);
        var registered = Find(profile)
            ?? throw new NotSupportedException($"Unsupported battle profile '{profile.Key}'.");
        var definition = registered.Rules.SingleOrDefault(r => r.RuleId == "fuel");
        var expected = definition is null ? null : FuelSettings.Parse(definition);
        // Replay derives the same settings from the catalog. A scope cannot change consent.
        fuel ??= expected;
        if (fuel != expected)
            throw new NotSupportedException("Fuel settings do not match the selected profile.");
        if (fuel is not null)
        {
            movement = [.. movement,
                new("fuel", 0, target => new CheckFuelCommand(target, fuel.Cost)),
                new("fuel", 0, target => new BurnFuelCommand(target, fuel.Cost, () => target.Displaced), Writes: "fuel")];
        }
        return new BattleRules(registered, commands, new(movement), new(shots), fuel?.Capacity);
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

        return ready.Ships.All(ship => ship.Fuel == initialFuel);
    }
}
