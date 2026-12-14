namespace SpaceFleets.Contracts;

public interface IBattleInitializer
{
    // An identical replay returns the same ID. Conflicting content must not replace the accepted battle.
    BattleId Accept(BattleCreated battle);
}
