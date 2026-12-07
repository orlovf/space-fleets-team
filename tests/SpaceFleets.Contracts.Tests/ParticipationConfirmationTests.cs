using System;
using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class ParticipationConfirmationTests
{
    [Fact]
    public void ConsumerReceivesTheGroupAndPlayerThroughTheContract()
    {
        var groupId = new GroupId(Guid.NewGuid());
        var playerId = new PlayerId(Guid.NewGuid());
        var receiver = new RecordingSink();
        IParticipationConfirmationSink port = receiver;

        port.Submit(new ParticipationConfirmation(groupId, playerId));

        Assert.NotNull(receiver.Received);
        Assert.Equal(groupId, receiver.Received.GroupId);
        Assert.Equal(playerId, receiver.Received.PlayerId);
    }

    [Fact]
    public void ConfirmationExposesTheOriginalGroupAndPlayerGuids()
    {
        var groupGuid = Guid.Parse("73c9c24d-bf5a-4034-9a4f-7244cccb2969");
        var playerGuid = Guid.Parse("230bba87-2670-436e-a5e9-905936140019");
        var confirmation = new ParticipationConfirmation(new GroupId(groupGuid), new PlayerId(playerGuid));

        Assert.Equal(groupGuid, confirmation.GroupId.Value);
        Assert.Equal(playerGuid, confirmation.PlayerId.Value);
    }

    private sealed class RecordingSink : IParticipationConfirmationSink
    {
        public ParticipationConfirmation? Received { get; private set; }

        public void Submit(ParticipationConfirmation confirmation)
        {
            Received = confirmation;
        }
    }
}
