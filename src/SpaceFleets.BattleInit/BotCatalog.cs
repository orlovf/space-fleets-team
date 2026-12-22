using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public enum BotSetupStage { Created, Bound }

public sealed class BotCatalog
{
    public static readonly Key<BotFactory<IBattleBot>> Factory = new("bots.create");
    public static readonly Key<ImmutableArray<BotBinding>> Bindings = new("bots.bindings");

    private readonly Dictionary<BotRef, Func<IBattleBot>> constructors = new();
    private readonly Action<BattleId, BotSetupStage>? report;

    public BotCatalog(IReadOnlyDictionary<BotRef, Func<IBattleBot>> constructors,
        Action<BattleId, BotSetupStage>? report = null)
    {
        ArgumentNullException.ThrowIfNull(constructors);
        foreach (var (reference, create) in constructors)
        {
            ArgumentNullException.ThrowIfNull(create);
            this.constructors.Add(reference, create);
        }
        this.report = report;
    }

    public void Register(BattleScope scope, BattleCreated battle)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(battle);
        BattleInitializer.Validate(battle);
        scope.Register(Factory, () => Create);
        scope.Register(Bindings, () => Prepare(scope, battle));
    }

    private IBattleBot Create(BotRef reference) =>
        constructors.TryGetValue(reference, out var create)
            ? create()
            : throw new NotSupportedException($"Unknown bot '{reference.BotId}' version '{reference.Version}'.");

    private ImmutableArray<BotBinding> Prepare(BattleScope scope, BattleCreated battle)
    {
        var create = scope.Resolve(Factory);
        var first = battle.Participants[0];
        var second = battle.Participants[1];
        var left = scope.Own(create(first.Bot));
        var right = scope.Own(create(second.Bot));
        if (ReferenceEquals(left, right))
            throw new InvalidOperationException("Each participant requires a separate bot instance.");

        report?.Invoke(battle.BattleId, BotSetupStage.Created);
        var leftContext = new BotContext(battle.BattleId, first, scope.Orders);
        var rightContext = new BotContext(battle.BattleId, second, scope.Orders);
        left.Bind(leftContext);
        right.Bind(rightContext);
        report?.Invoke(battle.BattleId, BotSetupStage.Bound);
        return [new BotBinding(leftContext, left), new BotBinding(rightContext, right)];
    }
}
