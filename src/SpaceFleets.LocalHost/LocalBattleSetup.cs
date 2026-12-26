using System;
using System.Collections.Generic;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;
using SpaceFleets.Matchmaking;

namespace SpaceFleets.LocalHost;

public static class LocalBattleSetup
{
    public static RuleProfile Basic { get; } = new(new RuleProfileKey("basic", 2), 2, 1200, []);
    public static RuleProfileCatalog Profiles { get; } = RuleProfileCatalog.Create([Basic]);

    public static readonly Key<Func<IRotatable, int, ICommand>> Turn = new("commands.turn");
    public static readonly Key<Func<IDrive, ICommand>> StartMove = new("commands.start");
    public static readonly Key<Func<IWeapon, RocketId, ICommand>> Fire = new("commands.fire");
    public static readonly Key<Func<IMovable, BattleWorldSettings, ICommand>> Move = new("commands.move");
    public static readonly Key<MotionCommands> Commands = new("commands.motion");

    public static BattleScopeFactory CreateFactory(BotCatalog bots, Action<BattleScope, BattleCreated>? configure = null)
    {
        ArgumentNullException.ThrowIfNull(bots);
        return new BattleScopeFactory((scope, battle) =>
        {
            if (battle.SelectedProfile != Basic)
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
            configure?.Invoke(scope, battle);
        }, new Dictionary<(string, int), Action<BattleScope, RuleDefinition>>());
    }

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
