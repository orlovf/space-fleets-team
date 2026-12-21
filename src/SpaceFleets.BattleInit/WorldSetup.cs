using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public sealed class WorldSetup(Action<BattleWorld>? initialized = null)
{
    internal static readonly Key<BattleSetupOptions> Options = new("world.options");
    public static readonly Key<WorldFactory<BattleWorld>> Factory = new("world.create");
    public static readonly Key<BattleWorld> World = new("world.initial");

    public void Register(BattleScope scope, BattleCreated battle)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(battle);
        scope.Register(Factory, () => snapshot => BattleWorld.Create(snapshot, scope.Resolve(Options)));
        scope.Register(World, () =>
        {
            // Require both bindings even when the host registers the world first.
            _ = scope.Resolve(BotCatalog.Bindings);
            var world = scope.Resolve(Factory)(battle);
            ArgumentNullException.ThrowIfNull(world);
            if (world.Battle != battle || world.Options != scope.Resolve(Options))
                throw new InvalidOperationException("The world must match the registered battle and setup.");

            initialized?.Invoke(world);
            return world;
        });
    }
}
