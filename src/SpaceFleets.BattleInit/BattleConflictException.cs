using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public sealed class BattleConflictException(BattleId battleId)
    : InvalidOperationException($"Battle {battleId.Value} was already registered with different data.")
{
    public BattleId BattleId { get; } = battleId;
}
