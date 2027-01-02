using SpaceFleets.Contracts;

namespace SpaceFleets.LocalHost;

public enum RecordStatus { Applied, Duplicate, Conflict, Invalid }

public interface IBattleResultSink
{
    RecordStatus Record(BattleResult result);
}
