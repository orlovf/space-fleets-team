using System;

namespace SpaceFleets.Matchmaking;

public enum BattleDeliveryStatus { Delivered, AlreadyDelivered, Failed, Conflict, NotFound, InProgress }

public sealed record BattleDeliveryResult(BattleDeliveryStatus Status, Exception? Error = null);
