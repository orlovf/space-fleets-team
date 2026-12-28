using Xunit;

namespace SpaceFleets.Contracts.Tests;

public sealed class ShipActionKindTests
{
    [Fact]
    public void RefuelAppendsANewIdWithoutRenumberingExistingActions()
    {
        Assert.Equal(0, (int)new Turn(90).Kind);
        Assert.Equal(1, (int)new StartMove().Kind);
        Assert.Equal(2, (int)new Fire().Kind);
        Assert.Equal(3, (int)new Refuel().Kind);
        Assert.Equal(new Refuel(), new Refuel());
    }
}
