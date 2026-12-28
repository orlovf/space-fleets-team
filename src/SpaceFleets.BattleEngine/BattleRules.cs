using System;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// Only immutable descriptions are shared. Each assembly owns its command factories.
public sealed class BattleRules
{
    public static RuleProfile FuelProfile { get; } = new(new RuleProfileKey("extended-fuel", 1), 2, 1200,
        [new RuleDefinition("fuel", 1, [new RuleParameter("capacity", "100", "units"), new RuleParameter("cost", "1", "units")])]);
    public static RuleProfile MissilesProfile { get; } = new(new RuleProfileKey("extended-missiles", 1), 2, 1200,
        [new RuleDefinition("missiles", 1, [new RuleParameter("capacity", "10", "rockets")])]);
    public static RuleProfile FuelMissilesProfile { get; } = new(new RuleProfileKey("extended-fuel-missiles", 1),
        2, 1200, [.. FuelProfile.Rules, .. MissilesProfile.Rules]);
    public static ImmutableArray<RuleProfile> Profiles { get; } =
        [MotionCommands.BasicProfile, FuelProfile, MissilesProfile, FuelMissilesProfile];

    public RuleProfile Profile { get; }
    public MotionCommands Commands { get; }

    private readonly ActionPipeline<ShipMotionAdapter> movement;
    private readonly int? initialFuel;
    private readonly int? initialMissiles;
    private readonly ActionPipeline<FireContext> shots;

    private BattleRules(RuleProfile profile, MotionCommands commands,
        ActionPipeline<ShipMotionAdapter> movement, ActionPipeline<FireContext> shots, int? initialFuel, int? initialMissiles)
    {
        Profile = profile;
        Commands = commands;
        this.movement = movement;
        this.shots = shots;
        this.initialFuel = initialFuel;
        this.initialMissiles = initialMissiles;
    }

    internal ICommand Move(ShipMotionAdapter target, BattleWorldSettings field) =>
        movement.Compose(target, () => Commands.Move(target, field));

    internal ICommand Fire(FireContext context) =>
        shots.Compose(context, () => Commands.Fire(context.Weapon, context.Id));

    private static RuleProfile? Find(RuleProfile profile)
    {
        if (!RuleProfile.IsCompleteForV1(profile))
            return null;

        var canonical = profile.Canonicalize();
        return Profiles.FirstOrDefault(registered => registered == canonical);
    }

    public static bool Supports(RuleProfile profile) => Find(profile) is not null;

    public static BattleRules Build(RuleProfile profile, MotionCommands commands, FuelSettings? fuel = null,
        MissileSettings? missiles = null) =>
        Build(profile, commands, [], [], fuel, missiles);

    internal static BattleRules Build(RuleProfile profile, MotionCommands commands,
        ActionPart<ShipMotionAdapter>[] movement, ActionPart<FireContext>[] shots, FuelSettings? fuel = null,
        MissileSettings? missiles = null)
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
        var missileRule = registered.Rules.SingleOrDefault(r => r.RuleId == "missiles");
        var expectedMissiles = missileRule is null ? null : MissileSettings.Parse(missileRule);
        missiles ??= expectedMissiles;
        if (missiles != expectedMissiles)
            throw new NotSupportedException("Missile settings do not match the selected profile.");
        if (missiles is not null)
        {
            shots = [.. shots,
                new("missiles", 0, target => new CheckMissilesCommand(target)),
                new("missiles", 0, target => new DebitMissileCommand(target), Writes: "missiles")];
        }
        return new BattleRules(registered, commands, new(movement), new(shots), fuel?.Capacity, missiles?.Capacity);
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

        // No executable profile includes a tanker yet. Inspection at tick zero remains available.
        return ready.Tanker is null && ready.Ships.All(MatchesInitialResources);
    }

    private bool MatchesInitialResources(ShipSnapshot ship) =>
        ship.Fuel == initialFuel && ship.Missiles == initialMissiles;
}
