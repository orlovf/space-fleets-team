using System;
using System.Collections.Immutable;
using SpaceFleets.Contracts;
using Xunit;
using ApplicationId = SpaceFleets.Contracts.ApplicationId;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class BattleStateTests
{
    [Fact]
    public void ReplacingWorkingShipsDoesNotChangeTickZeroOrAnotherState()
    {
        var ready = CreateReady();
        var first = new BattleState(ready);
        var second = new BattleState(ready);
        Assert.Equal(ready, first.Ready);
        Assert.Equal(new BattleSnapshot(ready.Battle.BattleId, 0, ready.Ships), first.InitialSnapshot);
        Assert.Equal(ready.Ships.AsSpan(), first.Ships.AsSpan());
        var original = ready.Ships[0];
        var changed = original with { X = 281, Y = 77, HeadingDegrees = 90, Speed = 0, IsActive = false, Fuel = 0 };
        first.Ships[0] = changed;

        Assert.Equal(changed, first.Ships[0]);
        Assert.Equal(original, second.Ships[0]);
        Assert.Equal(original, ready.Ships[0]);
        Assert.Equal(original, first.InitialSnapshot.Ships[0]);
        Assert.Equal(first.InitialSnapshot, second.InitialSnapshot);
        Assert.Equal(ready.Ships[1], first.Ships[1]);
    }

    [Fact]
    public void ReadyAndSnapshotCompareOrderedShipValuesAcrossCopies()
    {
        var ready = CreateReady();
        var copy = ready with { Ships = [ready.Ships[0] with { }, ready.Ships[1] with { }] };
        var reversed = ImmutableArray.Create(ready.Ships[1], ready.Ships[0]);
        Assert.Equal(ready, copy);
        Assert.Equal(ready.GetHashCode(), copy.GetHashCode());
        Assert.False(ready.Equals(null));
        Assert.NotEqual(ready, copy with { Battle = ready.Battle with { BattleId = default } });
        Assert.NotEqual(ready, copy with { Settings = ready.Settings with { Seed = 1 } });
        Assert.NotEqual(ready, copy with { Ships = reversed });

        var snapshot = new BattleState(ready).InitialSnapshot;
        var other = new BattleState(copy).InitialSnapshot;
        Assert.Equal(snapshot, other);
        Assert.Equal(snapshot.GetHashCode(), other.GetHashCode());
        Assert.False(snapshot.Equals(null));
        Assert.NotEqual(snapshot, other with { BattleId = default });
        Assert.NotEqual(snapshot, other with { Tick = 1 });
        Assert.NotEqual(snapshot, other with { Ships = reversed });
        Assert.NotEqual(snapshot, other with { Ships = [ready.Ships[0] with { Fuel = 0 }, ready.Ships[1]] });
    }

    [Fact]
    public void MissingOrIncompleteRosterIsRejected()
    {
        var ready = CreateReady();
        Assert.Throws<ArgumentNullException>(() => new BattleState(null!));
        Assert.Throws<ArgumentNullException>(() => new BattleState(ready with { Battle = null! }));
        Assert.Throws<ArgumentNullException>(() => new BattleState(ready with { Settings = null! }));
        Reject(ready with { Battle = ready.Battle with { BattleId = default } });
        Reject(ready with { Battle = ready.Battle with { Participants = default } });
        Reject(ready with { Settings = ready.Settings with { ShipsPerFleet = 0 } });
        Reject(ready with { Settings = ready.Settings with { ShipsPerFleet = int.MaxValue } });
        Reject(ready with { Ships = default });
        Reject(ready with { Ships = [ready.Ships[0]] });
    }

    [Fact]
    public void AmbiguousOwnersAndMisplacedShipsAreRejected()
    {
        var ready = CreateReady();
        var first = ready.Battle.Participants[0];
        var second = ready.Battle.Participants[1];
        void RejectSides(BattleParticipant a, BattleParticipant b) =>
            Reject(ready with { Battle = ready.Battle with { Participants = [a, b] } });

        RejectSides(null!, second);
        RejectSides(first, null!);
        RejectSides(first, second with { PlayerId = first.PlayerId });
        RejectSides(first, second with { FleetId = first.FleetId });
        RejectSides(first with { PlayerId = default }, second);
        RejectSides(first, second with { FleetId = default });
        var ship = ready.Ships[0];
        Reject(ready with { Ships = [null!, ready.Ships[1]] });
        Reject(ready with { Ships = [ready.Ships[1], ship] });
        Reject(ready with { Ships = [ship with { Id = new ShipId(second.FleetId, 1) }, ready.Ships[1]] });
        Reject(ready with { Ships = [ship with { Id = new ShipId(first.FleetId, 2) }, ready.Ships[1]] });
    }

    private static void Reject(BattleReady ready) => Assert.Throws<ArgumentException>(() => new BattleState(ready));

    internal static BattleReady CreateReady()
    {
        static BattleParticipant Participant() => new(new PlayerId(Guid.NewGuid()), new ApplicationId(Guid.NewGuid()),
            new FleetId(Guid.NewGuid()), new BotRef("pilot", "1"));
        var first = Participant();
        var second = Participant();
        var battle = new BattleCreated(new BattleId(Guid.NewGuid()), new GroupId(Guid.NewGuid()),
            DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(30), [first, second],
            new RuleProfile(new RuleProfileKey("basic", 1), 2, 1200, []));
        return new BattleReady(battle, new BattleWorldSettings(640, 480, 1, Formation.Mirror, 80, 7.5, 15, 42),
            [new ShipSnapshot(new ShipId(first.FleetId, 1), first.PlayerId, 80, 240, 0, 7.5, 15, true, null),
             new ShipSnapshot(new ShipId(second.FleetId, 1), second.PlayerId, 560, 240, 180, 7.5, 15, true, null)]);
    }
}
