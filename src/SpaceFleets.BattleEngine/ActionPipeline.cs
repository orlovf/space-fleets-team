using System;
using System.Collections.Generic;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

internal sealed record ActionPart<T>(string RuleId, int Priority, Func<T, ICommand> Create,
    string? Writes = null, bool ReplacesBase = false);

// Resolve ordering and ownership once per action in the battle. Only the target is per attempt.
internal sealed class ActionPipeline<T>
{
    private readonly List<Func<T, ICommand>> checks = new();
    private readonly List<Func<T, ICommand>> debits = new();
    private readonly Func<T, ICommand>? replacement;

    internal ActionPipeline(params ActionPart<T>[] parts)
    {
        var owners = new HashSet<string>(StringComparer.Ordinal);
        foreach (var part in parts.OrderBy(p => p.Priority).ThenBy(p => p.RuleId, StringComparer.Ordinal))
        {
            if (part.Writes is { } resource && !owners.Add(resource))
                throw new InvalidOperationException($"Conflicting owners for '{resource}'.");
            if (part.ReplacesBase)
            {
                if (replacement is not null)
                    throw new InvalidOperationException("Conflicting replacements for the base command.");
                replacement = part.Create;
            }
            else if (part.Writes is null)
                checks.Add(part.Create);
            else
                debits.Add(part.Create);
        }
    }

    internal ICommand Compose(T target, Func<ICommand> createBase)
    {
        ICommand CreateAction() => replacement is null ? createBase() : replacement(target);
        if (checks.Count == 0 && debits.Count == 0)
            return CreateAction();

        var sequence = new ICommand[checks.Count + 1 + debits.Count];
        var index = 0;
        foreach (var check in checks)
            sequence[index++] = check(target);
        sequence[index++] = checks.Count == 0 ? CreateAction() : new DeferredCommand(CreateAction);
        foreach (var debit in debits)
            sequence[index++] = debit(target);
        return new CompositeCommand(sequence);
    }

    // A failed guard must not even invoke the configured action factory.
    private sealed class DeferredCommand(Func<ICommand> create) : ICommand
    {
        private readonly Lazy<ICommand> command = new(create, isThreadSafe: false);
        public bool Execute() => command.Value.Execute();
        public OrderRejectionReason RejectionReason => command.Value.RejectionReason;
    }
}
