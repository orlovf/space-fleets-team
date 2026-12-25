using System.Collections.Immutable;

namespace SpaceFleets.Contracts;

// The host supplies a sink bound to one participant, never the entire battle inbox.
public interface IOrderSink
{
    OrderReceipt Submit(ShipOrder order);
    ImmutableArray<OrderReceipt> SubmitBatch(ImmutableArray<ShipOrder> orders);
}
