using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace SpaceFleets.BattleInit;

public sealed record Key<T>(string Name) where T : notnull;

// One owner per battle. Register scoped services or delegates that create individual commands.
public sealed class BattleScope : IDisposable
{
    private readonly Dictionary<object, Lazy<object>> services = new();
    private readonly HashSet<object> overridden = new();
    private readonly Stack<IDisposable> resources = new();
    private readonly ConditionalWeakTable<IDisposable, object> owners;
    private readonly object ownerToken = new();
    private bool sealedRegistrations;
    internal OrderGate Orders { get; } = new();

    public BattleScope() : this(new()) { }

    internal BattleScope(ConditionalWeakTable<IDisposable, object> owners) => this.owners = owners;

    public void Register<T>(Key<T> key, Func<T> factory) where T : notnull =>
        Bind(key, factory, replace: false);

    public void Override<T>(Key<T> key, Func<T> factory) where T : notnull =>
        Bind(key, factory, replace: true);

    internal void BeginOverrideLayer() => overridden.Clear();

    private void Bind<T>(Key<T> key, Func<T> factory, bool replace) where T : notnull
    {
        ObjectDisposedException.ThrowIf(Orders.IsDisposed, this);
        ArgumentNullException.ThrowIfNull(key);
        ArgumentException.ThrowIfNullOrWhiteSpace(key.Name);
        ArgumentNullException.ThrowIfNull(factory);
        if (sealedRegistrations)
            throw new InvalidOperationException("Battle registrations are closed.");
        if (services.ContainsKey(key) != replace)
            throw new InvalidOperationException(replace
                ? $"Cannot override missing dependency '{key.Name}'."
                : $"Duplicate dependency '{key.Name}'.");
        if (replace && !overridden.Add(key))
            throw new InvalidOperationException($"Conflicting overrides for '{key.Name}'.");

        services[key] = new Lazy<object>(() => Own(factory()));
    }

    public T Resolve<T>(Key<T> key) where T : notnull
    {
        ObjectDisposedException.ThrowIf(Orders.IsDisposed, this);
        ArgumentNullException.ThrowIfNull(key);
        if (!services.TryGetValue(key, out var service))
            throw new KeyNotFoundException($"Unknown battle dependency '{key.Name}'.");

        sealedRegistrations = true;
        return (T)service.Value;
    }

    // The setup owner can also transfer resources created outside registered factories.
    public T Own<T>(T value) where T : notnull
    {
        ObjectDisposedException.ThrowIf(Orders.IsDisposed, this);
        ArgumentNullException.ThrowIfNull(value);
        if (value is IDisposable resource)
        {
            // Keep the claim while the instance is reachable, even during and after cleanup.
            if (owners.TryAdd(resource, ownerToken))
                resources.Push(resource);
            else if (owners.GetOrAdd(resource, ownerToken) != ownerToken)
                throw new InvalidOperationException("Another battle scope already claimed this resource.");
        }
        return value;
    }

    internal void Initialize()
    {
        ObjectDisposedException.ThrowIf(Orders.IsDisposed, this);
        sealedRegistrations = true;
        // Build only the final registrations, after all profile and local overrides.
        foreach (var service in services.Values)
            _ = service.Value;
    }

    internal void Rollback(Exception failure)
    {
        try
        {
            Dispose();
        }
        catch (AggregateException cleanupError)
        {
            throw new AggregateException(failure, cleanupError);
        }
    }

    public void Dispose()
    {
        if (!Orders.TryDispose())
            return;

        services.Clear();
        overridden.Clear();
        List<Exception> errors = new();
        while (resources.TryPop(out var resource))
        {
            try
            {
                resource.Dispose();
            }
            catch (Exception error)
            {
                errors.Add(error);
            }
        }

        if (errors.Count != 0)
            throw new AggregateException("Battle resource cleanup failed.", errors);
    }
}
