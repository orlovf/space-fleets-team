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
    internal BotContext(BattleId battleId, BattleParticipant participant)
    {
        BattleId = battleId;
        PlayerId = participant.PlayerId;
        FleetId = participant.FleetId;
        Bot = participant.Bot;
    }

    public BattleId BattleId { get; }
    public PlayerId PlayerId { get; }
    public FleetId FleetId { get; }
    public BotRef Bot { get; }

    // Preparation has no queue. The battle and player are fixed by the binding.
    public OrderRejection ProbeOrder(FleetId target) =>
        target == FleetId ? OrderRejection.Closed : OrderRejection.ForeignFleet;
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
