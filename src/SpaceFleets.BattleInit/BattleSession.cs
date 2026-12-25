using System;
using System.Collections.Immutable;
using System.Threading;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public interface IBattleStarter
{
    // Inspect the closed session synchronously. False or an exception means no retention.
    // True commits the receiver to ownership. Use it only once OrdersOpen is visible.
    bool Start(BattleSession session);
}

public sealed class BattleSession : IDisposable
{
    internal BattleSession(BattleScope scope, BattleCreated battle, BattleSetupOptions options)
    {
        Scope = scope;
        World = scope.Resolve(WorldSetup.World);
        Bindings = scope.Resolve(BotCatalog.Bindings);
        if (World.Battle != battle || World.Options != options)
            throw new InvalidOperationException("The prepared world does not match the registered battle.");
        if (Bindings.AsSpan().Length != battle.Participants.Length)
            throw new InvalidOperationException("Both bot bindings are required.");
        for (var i = 0; i < Bindings.Length; i++)
        {
            var context = Bindings[i].Context;
            if (context.Orders != scope.Orders || context.BattleId != battle.BattleId ||
                context.Participant != battle.Participants[i])
                throw new InvalidOperationException("The bindings do not belong to this session.");
        }
    }

    public int InitialTick => BattleReady.StartTick;
    public BattleWorld World { get; }
    public ImmutableArray<BotBinding> Bindings { get; }
    public BattleScope Scope { get; }
    public bool OrdersOpen => Scope.Orders.IsOpen;

    public void Dispose() => Scope.Dispose();
}

// Bot contexts share this small state without retaining their scope or the registry.
internal sealed class OrderGate
{
    private const int Pending = 0, Open = 1, Disposed = 2;
    private int state;

    internal bool IsOpen => Volatile.Read(ref state) == Open;
    internal bool WasOpened => (Volatile.Read(ref state) & Open) != 0;
    internal bool IsDisposed => (Volatile.Read(ref state) & Disposed) != 0;

    internal bool TryActivate() => Interlocked.CompareExchange(ref state, Open, Pending) == Pending;

    // Closing admission must preserve the transfer even after the receiver releases the scope.
    internal bool TryDispose() => (Interlocked.Or(ref state, Disposed) & Disposed) == 0;
}
