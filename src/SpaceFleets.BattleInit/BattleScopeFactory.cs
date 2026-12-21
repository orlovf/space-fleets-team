using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public sealed class BattleScopeFactory
{
    private readonly ConditionalWeakTable<IDisposable, object> owners = new();
    private readonly Action<BattleScope, BattleCreated> defaults;
    private readonly Dictionary<(string RuleId, int Version), Action<BattleScope, RuleDefinition>> rules;

    public BattleScopeFactory(Action<BattleScope, BattleCreated> defaults,
        IReadOnlyDictionary<(string RuleId, int Version), Action<BattleScope, RuleDefinition>> rules)
    {
        ArgumentNullException.ThrowIfNull(defaults);
        ArgumentNullException.ThrowIfNull(rules);
        this.defaults = defaults;
        this.rules = new(rules);
    }

    public BattleScope Create(BattleCreated battle, Action<BattleScope>? overrides = null,
        BattleSetupOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(battle);
        if (!RuleProfile.IsCompleteForV1(battle.SelectedProfile))
            throw new ArgumentException("Expected a complete v1 profile.", nameof(battle));

        var scope = new BattleScope(owners);
        try
        {
            scope.Register(WorldSetup.Options, () => options ?? new BattleSetupOptions());
            defaults(scope, battle);
            // Two rules must not silently replace each other's implementation.
            scope.BeginOverrideLayer();
            foreach (var rule in battle.SelectedProfile.Rules)
            {
                if (!rules.TryGetValue((rule.RuleId, rule.Version), out var configure))
                    throw new NotSupportedException($"Unsupported rule '{rule.RuleId}' version {rule.Version}.");
                configure(scope, rule);
            }

            scope.BeginOverrideLayer();
            overrides?.Invoke(scope);
            scope.Initialize();
            return scope;
        }
        catch (Exception setupError)
        {
            try
            {
                scope.Dispose();
            }
            catch (AggregateException cleanupError)
            {
                throw new AggregateException(setupError, cleanupError);
            }
            throw;
        }
    }
}
