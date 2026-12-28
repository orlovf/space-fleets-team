using System;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class MeteorSnapshotTests
{
    [Fact]
    public void SnapshotsCompareMeteorValuesInOrderAcrossCopies()
    {
        var battle = new BattleId(Guid.NewGuid());
        var left = new MeteorSnapshot(new MeteorId(battle, 1, 0), 50, 590, 270, 100, 10);
        var right = left with { Id = new MeteorId(battle, 1, 1), X = 950 };
        var snapshot = new BattleSnapshot(battle, 100, []) { Meteors = [left, right] };
        var copy = snapshot with { Meteors = [left with { }, right with { }] };

        Assert.Equal(snapshot, copy);
        Assert.Equal(snapshot.GetHashCode(), copy.GetHashCode());
        Assert.NotEqual(snapshot, copy with { Meteors = [right, left] });
        Assert.NotEqual(snapshot, copy with { Meteors = [left with { Y = 580 }, right] });
        Assert.NotEqual(snapshot, copy with { Meteors = [left with { Id = left.Id with { Wave = 2 } }, right] });
    }

    [Fact]
    public void ExitedPathAffectsEqualityEvenWithoutActiveMeteors()
    {
        var battle = new BattleId(Guid.NewGuid());
        var start = new MeteorSnapshot(new MeteorId(battle, 1, 0), 50, 5, 270, 100, 10);
        var path = new MeteorPath(start, start with { Y = 0 }, 0.5, true);
        var snapshot = new BattleSnapshot(battle, 160, []) { MeteorPaths = [path] };
        var copy = snapshot with { MeteorPaths = [path with { Start = start with { } }] };

        Assert.Empty(snapshot.Meteors);
        Assert.Equal(snapshot, copy);
        Assert.Equal(snapshot.GetHashCode(), copy.GetHashCode());
        Assert.NotEqual(snapshot, copy with { MeteorPaths = [] });
        Assert.NotEqual(snapshot, copy with { MeteorPaths = [path with { EndFraction = 1 }] });
        Assert.NotEqual(snapshot, copy with { MeteorPaths = [path with { Exited = false }] });
    }
}
