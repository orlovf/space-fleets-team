namespace SpaceFleets.Contracts;

public enum OrderStatus { Accepted, Rejected, Conflict, Closed, CapacityExceeded }

public enum OrderRejectionReason
{
    WrongBattle,
    WrongPlayer,
    EmptyOrderId,
    ForeignFleet,
    UnknownShip,
    InactiveShip,
    StaleTick,
    FutureTick,
    MissingAction,
    InvalidTurn,
    SlotTaken,
    AlreadyMoving,
    CommandRejected,
    UnsupportedAction,
    InsufficientFuel,
    NoMissiles,
    OutOfRange,
    TankFull,
    TankerEmpty
}

// Accepted means admitted to the tick. It says nothing about the result of execution.
public sealed record OrderReceipt(ShipOrder Order, OrderStatus Status, OrderRejectionReason? Reason = null);
