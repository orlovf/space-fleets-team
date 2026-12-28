using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using SpaceFleets.BattleEngine;
using SpaceFleets.Contracts;
using SpaceFleets.LocalHost;
using Xunit;

namespace SpaceFleets.Integration.Tests;

internal sealed record RulePacket(int Tick, PlayerId Sender, ImmutableArray<ShipOrder> Orders);

internal sealed record RuleRecording(BattleReady Ready, Guid EngineVersion, DateTimeOffset CompletedAt,
    ImmutableArray<RulePacket> Packets, ImmutableArray<PlayerReceipts> Replies, ImmutableArray<BattleSnapshot> Frames)
{
    internal void AssertReplay()
    {
        Assert.Equal(EngineVersion, typeof(BattleState).Module.ModuleVersionId);
        var results = new List<BattleResult>();
        var replay = BattleState.ForReplay(Ready, new BattleFlow { Now = CompletedAt }, results.Add);
        Assert.Equal(Frames[0], replay.InitialSnapshot);
        Assert.Equal((Frames.Length - 1) * Ready.Battle.Participants.Length, Packets.Length);
        Assert.Equal(Packets.Length, Replies.Length);

        var index = 0;
        for (var tick = 1; tick < Frames.Length; tick++)
        {
            replay.Orders.OpenTick(tick);
            foreach (var side in Ready.Battle.Participants)
            {
                var packet = Packets[index];
                var reply = Replies[index++];
                Assert.Equal(tick, packet.Tick);
                Assert.Equal(side.PlayerId, packet.Sender);
                Assert.Equal(side.PlayerId, reply.Sender);
                var receipts = replay.Orders.Bind(packet.Sender).SubmitBatch(packet.Orders);
                Assert.Equal<OrderReceipt>(reply.Receipts, receipts);
            }
            Assert.Equal(Frames[tick], replay.Advance(tick));
        }

        Assert.Equal(Frames[^1].Result, Assert.Single(results));
        Assert.Equal(Frames[^1].Result, replay.Result);
    }
}
