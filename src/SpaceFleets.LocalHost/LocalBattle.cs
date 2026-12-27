using System;
using System.Collections.Immutable;
using SpaceFleets.BattleEngine;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;

namespace SpaceFleets.LocalHost;

// One sequential owner. The handle is published only after BattleInit completes HandOff.
public sealed class LocalBattle : IDisposable
{
    private sealed class Starter(TimeProvider? clock) : IBattleStarter
    {
        internal LocalBattle? Accepted { get; private set; }

        public bool Start(BattleSession session)
        {
            // BattleSession already validated the order, participants and shared gate.
            if (!BattleRules.Supports(session.World.Battle.SelectedProfile))
                return false;
            foreach (var binding in session.Bindings)
            {
                if (binding.Bot is not (IScenarioBot or LocalTestBot))
                    return false;
            }

            var ready = BattleReadyMapper.FromWorld(session.World);
            var rules = session.Scope.Resolve(LocalBattleSetup.Rules);
            if (!ReferenceEquals(rules.Commands, session.Scope.Resolve(LocalBattleSetup.Commands)))
                return false;
            Accepted = new LocalBattle(session, BattleState.FromRules(ready, rules, clock));
            return true;
        }
    }

    private sealed record Runtime(BattleSession Session, BattleState State);
    private Runtime? runtime;
    private bool busy;

    private LocalBattle(BattleSession session, BattleState state)
    {
        runtime = new Runtime(session, state);
        CurrentSnapshot = state.InitialSnapshot;
    }

    public BattleSnapshot CurrentSnapshot { get; private set; }
    public ImmutableArray<PlayerReceipts> LastReceipts { get; private set; } = [];

    public static LocalBattle? PrepareAndStart(BattleInitializer initializer, BattleId id,
        BattleScopeFactory factory, TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(initializer);
        var starter = new Starter(timeProvider);
        // On refusal or failed activation the short-lived starter cannot escape to the caller.
        if (!initializer.PrepareAndStart(id, factory, starter))
            return null;
        var battle = starter.Accepted!;
        ObjectDisposedException.ThrowIf(!battle.runtime!.Session.OrdersOpen, battle);
        return battle;
    }

    public BattleSnapshot Advance(int expectedTick)
    {
        RejectReentry();
        ObjectDisposedException.ThrowIf(runtime is null, this);
        var (session, state) = runtime;
        ObjectDisposedException.ThrowIf(!session.OrdersOpen, this);
        var previous = CurrentSnapshot;
        if (expectedTick == previous.Tick)
            return state.Advance(expectedTick);

        // OpenTick rejects stale, skipped, terminal and failed steps before polling either bot.
        state.Orders.OpenTick(expectedTick);
        busy = true;
        try
        {
            var replies = ImmutableArray.CreateBuilder<PlayerReceipts>(session.Bindings.Length);
            foreach (var binding in session.Bindings)
            {
                var sender = binding.Context.PlayerId;
                var orders = binding.Bot is IScenarioBot bot ? bot.GetOrders(previous) : [];
                var receipts = state.Orders.Bind(sender).SubmitBatch(orders);
                replies.Add(new PlayerReceipts(sender, receipts));
            }

            var snapshot = state.Advance(expectedTick);
            LastReceipts = replies.MoveToImmutable();
            CurrentSnapshot = snapshot;
            return snapshot;
        }
        catch
        {
            // Never replay a partial poll or execute the first side's packet on its own.
            state.Orders.Close();
            throw;
        }
        finally
        {
            busy = false;
        }
    }

    public void Dispose()
    {
        RejectReentry();
        var owned = runtime;
        if (owned is null)
            return;
        runtime = null;
        owned.State.Orders.Close();
        owned.Session.Dispose();
    }

    private void RejectReentry()
    {
        if (busy)
            throw new InvalidOperationException("Busy");
    }
}
