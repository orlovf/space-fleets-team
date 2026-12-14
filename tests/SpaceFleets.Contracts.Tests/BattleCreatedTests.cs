using System;
using System.Collections.Immutable;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class BattleCreatedTests
{
    [Fact]
    public void BattleEqualityComparesTheEntireSnapshotStructurally()
    {
        var battleId = new BattleId(Guid.NewGuid());
        var groupId = new GroupId(Guid.NewGuid());
        var player = new BattleParticipant(new PlayerId(Guid.NewGuid()), new ApplicationId(Guid.NewGuid()),
            new FleetId(Guid.NewGuid()), new BotRef("bot", "v1"));
        var profileKey = new RuleProfileKey("basic", 1);
        var battle = new BattleCreated(battleId, groupId, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch.AddSeconds(30),
            [player], new RuleProfile(profileKey, 2, 1200, [new RuleDefinition("fuel", 1, [])]));
        var copy = new BattleCreated(battleId, groupId, battle.CreatedAt, battle.ConnectDeadline,
            ImmutableArray.Create(player with { Bot = new BotRef("bot", "v1") }),
            new RuleProfile(profileKey, 2, 1200, [new RuleDefinition("fuel", 1, [])]));

        Assert.Equal(battle, copy);
        Assert.Equal(battle.GetHashCode(), copy.GetHashCode());
        Assert.False(battle.Equals(null));
        Assert.NotEqual(battle, copy with { BattleId = new BattleId(Guid.NewGuid()) });
        Assert.NotEqual(battle, copy with { GroupId = new GroupId(Guid.NewGuid()) });
        Assert.NotEqual(battle, copy with { CreatedAt = battle.CreatedAt.AddSeconds(1) });
        Assert.NotEqual(battle, copy with { ConnectDeadline = battle.ConnectDeadline.AddSeconds(1) });
        Assert.NotEqual(battle, copy with { Participants = [player with { ApplicationId = new ApplicationId(Guid.NewGuid()) }] });
        Assert.NotEqual(battle, copy with { Participants = [player with { FleetId = new FleetId(Guid.NewGuid()) }] });
        Assert.NotEqual(battle, copy with { SelectedProfile = copy.SelectedProfile with { Rules = [] } });
    }
}
