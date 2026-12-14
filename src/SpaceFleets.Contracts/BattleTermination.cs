namespace SpaceFleets.Contracts;

public sealed record BattleTermination(BattleId BattleId, BattleEndReason Reason);
