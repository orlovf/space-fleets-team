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
    private static readonly RuleDefinition RefuelRule = new("refuel", 1,
        [new RuleParameter("range", "100", "distance"), new RuleParameter("stock", "300", "units"),
            new RuleParameter("transfer", "30", "units")]);
    public static RuleProfile FuelRefuelProfile { get; } = new(new RuleProfileKey("extended-fuel-refuel", 1),
        2, 1200, [.. FuelProfile.Rules, RefuelRule]);
    public static RuleProfile FuelMissilesRefuelProfile { get; } = new(new RuleProfileKey("extended-fuel-missiles-refuel", 1),
        2, 1200, [.. FuelMissilesProfile.Rules, RefuelRule]);
    public static ImmutableArray<RuleProfile> Profiles { get; } =
        [MotionCommands.BasicProfile, FuelProfile, MissilesProfile, FuelMissilesProfile, FuelRefuelProfile, FuelMissilesRefuelProfile];

    public RuleProfile Profile { get; }
    public MotionCommands Commands { get; }

    private readonly ActionPipeline<ShipMotionAdapter> movement;
    private readonly int? initialFuel;
    private readonly int? initialMissiles;
    internal MeteorSchedule? Meteors { get; }
    private readonly RefuelSettings? refuel;
    private readonly ActionPipeline<FireContext> shots;

    private BattleRules(RuleProfile profile, MotionCommands commands,
        ActionPipeline<ShipMotionAdapter> movement, ActionPipeline<FireContext> shots, int? initialFuel,
        int? initialMissiles, RefuelSettings? refuel, MeteorSchedule? meteors)
    {
        Profile = profile;
        Commands = commands;
        this.movement = movement;
        this.shots = shots;
        this.initialFuel = initialFuel;
        this.initialMissiles = initialMissiles;
        this.refuel = refuel;
        Meteors = meteors;
    }

    internal RefuelCommand Refuel(IFuelTank tank, IFuelSource source, double distance) =>
        new(tank, source, distance, initialFuel!.Value, refuel!);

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
        MissileSettings? missiles = null, RefuelSettings? refuel = null) =>
        Build(profile, commands, [], [], fuel, missiles, refuel);

    internal static BattleRules Build(RuleProfile profile, MotionCommands commands,
        ActionPart<ShipMotionAdapter>[] movement, ActionPart<FireContext>[] shots, FuelSettings? fuel = null,
        MissileSettings? missiles = null, RefuelSettings? refuel = null, MeteorSchedule? meteors = null)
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
        var source = registered.Rules.SingleOrDefault(r => r.RuleId == "refuel");
        var expectedRefuel = source is null ? null : RefuelSettings.Parse(source);
        refuel ??= expectedRefuel;
        if (refuel != expectedRefuel)
            throw new NotSupportedException("Refuel settings do not match the selected profile.");
        return new BattleRules(registered, commands, new(movement), new(shots), fuel?.Capacity, missiles?.Capacity, refuel, meteors);
    }

    internal bool Matches(BattleReady ready)
    {
        if (Profile != ready.Battle.SelectedProfile.Canonicalize())
            return false;

        try
        {
            ready.Settings.Validate();
            Meteors?.Validate(ready.Settings);
        }
        catch (ArgumentException)
        {
            return false;
        }

        var tanker = refuel is null ? null : new TankerSnapshot(ready.Settings.Width / 2, ready.Settings.Height / 2, refuel.Stock);
        return ready.Tanker == tanker && ready.Ships.All(MatchesInitialResources);
    }

    private bool MatchesInitialResources(ShipSnapshot ship) =>
        ship.Fuel == initialFuel && ship.Missiles == initialMissiles;
}
