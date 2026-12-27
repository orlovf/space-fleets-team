using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class FuelCommandTests
{
    private static BattleReady Ready()
    {
        var source = BattleStateTests.CreateReady();
        return source with
        {
            Battle = source.Battle with { SelectedProfile = BattleRules.FuelProfile },
            Ships = [.. source.Ships.Select(s => s with { Fuel = 100 })]
        };
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(99)]
    [InlineData(101)]
    public void ReplayRequiresTheFullInitialTankOnEveryShip(int? amount)
    {
        var ready = Ready();
        var altered = ready with { Ships = [ready.Ships[0], ready.Ships[1] with { Fuel = amount }] };
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(altered));
    }

    [Fact]
    public void NeitherUnboundCommandsNorCustomCostsCanBypassConsent()
    {
        var ready = Ready();
        Assert.Throws<NotSupportedException>(() => new BattleState(ready).Advance(1));
        Assert.Throws<NotSupportedException>(() => BattleRules.Build(ready.Battle.SelectedProfile,
            new MotionCommands(), new FuelSettings(100, 0)));
    }

    [Fact]
    public void VerticalMoveChargesOnceAndRepeatedStepDoesNotChargeAgain()
    {
        var ready = Ready();
        var start = ready.Ships[0] with { HeadingDegrees = 90 };
        var state = BattleState.ForReplay(ready with { Ships = [start, ready.Ships[1]] });
        var first = state.Advance(1);
        Assert.Equal(start with { Y = start.Y + 0.75, Fuel = 99 }, first.Ships[0]);
        Assert.Same(first, state.Advance(1));
        Assert.Equal(98, state.Advance(2).Ships[0].Fuel);
        Assert.Equal(99, first.Ships[0].Fuel);
    }

    [Fact]
    public void EmptyTankRejectsEvenAnOutwardAttemptAtTheWall()
    {
        var ready = Ready();
        var ship = ready.Ships[0] with { X = 625, Fuel = 0 };
        var adapter = new ShipMotionAdapter(ship);
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands());
        var command = rules.Move(adapter, ready.Settings);
        Assert.False(command.Execute());
        Assert.Equal(OrderRejectionReason.InsufficientFuel, command.RejectionReason);
        Assert.Equal(ship, adapter.Snapshot());
    }

    private sealed class LateCheck(IFuelTank tank, bool failTick) : ICommand
    {
        public bool Execute()
        {
            Assert.Equal(99, tank.Remaining);
            return failTick ? throw new ApplicationException() : false;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RefusalOrExceptionAfterDebitCannotCommitFuelOrMotion(bool failTick)
    {
        var ready = Ready();
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(),
            [new("late", 1, ship => new LateCheck(ship, failTick), Writes: "other")], []);
        var state = BattleState.FromRules(ready, rules);
        if (failTick)
        {
            Assert.Throws<ApplicationException>(() => state.Advance(1));
            Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
        }
        else
        {
            var tick = state.Advance(1);
            Assert.Equal(2, tick.Events.Count(e => e.Kind == BattleEventKind.MovementRejected));
        }
        Assert.Equal(ready.Ships.AsSpan(), state.CurrentSnapshot.Ships.AsSpan());
    }
}
