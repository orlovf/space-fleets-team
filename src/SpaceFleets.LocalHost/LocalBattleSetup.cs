using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;

namespace SpaceFleets.LocalHost;

public static class LocalBattleSetup
{
    public static RuleProfile Basic => MotionCommands.BasicProfile;
    public static RuleProfile Fuel => BattleRules.FuelProfile;
    public static RuleProfile Missiles => BattleRules.MissilesProfile;
    public static RuleProfile FuelMissiles => BattleRules.FuelMissilesProfile;
    public static RuleProfile FuelRefuel => BattleRules.FuelRefuelProfile;
    public static RuleProfile FuelMissilesRefuel => BattleRules.FuelMissilesRefuelProfile;
    public static RuleProfile Meteors => BattleRules.MeteorsProfile;
    public static RuleProfile FuelMeteors => BattleRules.FuelMeteorsProfile;
    public static RuleProfile MeteorsMissiles => BattleRules.MeteorsMissilesProfile;
    public static RuleProfile FuelMeteorsMissiles => BattleRules.FuelMeteorsMissilesProfile;
    public static RuleProfile FuelMeteorsRefuel => BattleRules.FuelMeteorsRefuelProfile;
    public static RuleProfile FuelMeteorsMissilesRefuel => BattleRules.FuelMeteorsMissilesRefuelProfile;
    public static RuleProfileCatalog Profiles { get; } = RuleProfileCatalog.Create(BattleRules.Profiles);

    public static readonly Key<Func<IRotatable, int, ICommand>> Turn = new("commands.turn");
    public static readonly Key<Func<IDrive, ICommand>> StartMove = new("commands.start");
    public static readonly Key<Func<IWeapon, RocketId, ICommand>> Fire = new("commands.fire");
    public static readonly Key<Func<IMovable, BattleWorldSettings, ICommand>> Move = new("commands.move");
    public static readonly Key<MotionCommands> Commands = new("commands.motion");

    public static readonly Key<BattleRules> Rules = new("battle.rules");

    /// <summary>Registers defaults and invokes configure separately for each battle.</summary>
    /// <remarks>
    /// Create stateful command factories and their mutable dependencies inside each scope.
    /// Overrides must never capture mutable state shared between battles. For example,
    /// use scope.Override(Commands, () => new CustomCommands()).
    /// </remarks>
    public static BattleScopeFactory CreateFactory(BotCatalog bots, Action<BattleScope, BattleCreated>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bots);
        return new BattleScopeFactory((scope, battle) =>
        {
            if (!BattleRules.Supports(battle.SelectedProfile))
                throw new NotSupportedException($"Unsupported battle profile '{battle.SelectedProfile.Key}'.");

            bots.Register(scope, battle);
            new WorldSetup().Register(scope, battle);
            var defaults = new MotionCommands();
            scope.Register(Turn, () => defaults.Turn);
            scope.Register(StartMove, () => defaults.StartMove);
            scope.Register(Fire, () => defaults.Fire);
            scope.Register(Move, () => defaults.Move);
            // Resolve the final factories at initialization. Commands never need the scope during a tick.
            scope.Register(Commands, () => new ScopedCommands(scope.Resolve(Turn), scope.Resolve(StartMove),
                scope.Resolve(Fire), scope.Resolve(Move)));
            scope.Register(Rules, () => BattleRules.Build(battle.SelectedProfile, scope.Resolve(Commands),
                battle.SelectedProfile.Rules.Any(r => r.RuleId == "fuel") ? scope.Resolve(FuelOptions) : null,
                battle.SelectedProfile.Rules.Any(r => r.RuleId == "missiles") ? scope.Resolve(MissileOptions) : null,
                battle.SelectedProfile.Rules.Any(r => r.RuleId == "refuel") ? scope.Resolve(RefuelOptions) : null,
                battle.SelectedProfile.Rules.Any(r => r.RuleId == "meteors") ? scope.Resolve(MeteorOptions) : null));
            configure?.Invoke(scope, battle);
        }, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>
        {
            // BattleRules.Build installs the same mandatory pipeline for the host and replay.
            [("fuel", 1)] = (scope, rule) => scope.Register(FuelOptions, () => FuelSettings.Parse(rule)),
            [("missiles", 1)] = (scope, rule) => scope.Register(MissileOptions, () => MissileSettings.Parse(rule)),
            [("refuel", 1)] = (scope, rule) => scope.Register(RefuelOptions, () => RefuelSettings.Parse(rule)),
            [("meteors", 1)] = (scope, rule) => scope.Register(MeteorOptions, () => rule)
        });
    }

    private static readonly Key<FuelSettings> FuelOptions = new("rules.fuel");
    private static readonly Key<MissileSettings> MissileOptions = new("rules.missiles");
    private static readonly Key<RefuelSettings> RefuelOptions = new("rules.refuel");
    private static readonly Key<RuleDefinition> MeteorOptions = new("rules.meteors");

    private sealed class ScopedCommands(
        Func<IRotatable, int, ICommand> turn,
        Func<IDrive, ICommand> start,
        Func<IWeapon, RocketId, ICommand> fire,
        Func<IMovable, BattleWorldSettings, ICommand> move) : MotionCommands
    {
        public override ICommand Turn(IRotatable target, int deltaDegrees) => turn(target, deltaDegrees);
        public override ICommand StartMove(IDrive target) => start(target);
        public override ICommand Fire(IWeapon target, RocketId id) => fire(target, id);
        public override ICommand Move(IMovable target, BattleWorldSettings field) => move(target, field);
    }
}
