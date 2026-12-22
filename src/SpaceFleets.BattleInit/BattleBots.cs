using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public interface IBattleBot : IDisposable
{
    void Bind(BotContext context);
}

public enum OrderRejection { Closed, ForeignFleet }

public sealed class BotContext
{
    internal BotContext(BattleId battleId, BattleParticipant participant, OrderGate orders)
    {
        Orders = orders;
        BattleId = battleId;
        Participant = participant;
    }

    public BattleId BattleId { get; }
    public PlayerId PlayerId => Participant.PlayerId;
    public FleetId FleetId => Participant.FleetId;
    public BotRef Bot => Participant.Bot;

    internal BattleParticipant Participant { get; }
    internal OrderGate Orders { get; }

    // Null means the side may submit. Probing never queues an order.
    public OrderRejection? ProbeOrder(FleetId target)
    {
        if (target != FleetId)
            return OrderRejection.ForeignFleet;
        return Orders.IsOpen ? null : OrderRejection.Closed;
    }
}

public sealed record BotBinding(BotContext Context, IBattleBot Bot);

public sealed class LocalTestBot : IBattleBot
{
    private bool disposed;
    public BotContext? Context { get; private set; }

    public void Bind(BotContext context)
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        ArgumentNullException.ThrowIfNull(context);
        if (Context is not null)
            throw new InvalidOperationException("The bot is already bound.");

        Context = context;
    }

    public void Dispose()
    {
        disposed = true;
        Context = null;
    }
}
