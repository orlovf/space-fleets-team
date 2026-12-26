using System.Collections.Immutable;
using SpaceFleets.BattleInit;
using SpaceFleets.Contracts;

namespace SpaceFleets.LocalHost;

// Trusted local scenarios only. The host chooses the order sink from the F-03 binding.
public interface IScenarioBot : IBattleBot
{
    ImmutableArray<ShipOrder> GetOrders(BattleSnapshot previous);
}

public sealed record PlayerReceipts(PlayerId Sender, ImmutableArray<OrderReceipt> Receipts);
