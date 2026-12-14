namespace SpaceFleets.Contracts;

public interface IBattleTerminationSink
{
    void Submit(BattleTermination termination);
}
