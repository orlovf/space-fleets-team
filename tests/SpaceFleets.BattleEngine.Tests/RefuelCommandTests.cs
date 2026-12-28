using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class RefuelCommandTests
{
    private static BattleReady Ready(double width = 180, double speed = 12.5)
    {
        var source = BattleStateTests.CreateReady();
        return source with
        {
            Battle = source.Battle with { SelectedProfile = BattleRules.FuelRefuelProfile },
            Settings = source.Settings with { Width = width, SideInset = 40, InitialSpeed = speed },
            Ships = [source.Ships[0] with { X = 40, Speed = speed, Fuel = 100 },
                source.Ships[1] with { X = width - 40, Speed = speed, Fuel = 100 }],
            Tanker = new TankerSnapshot(width / 2, 240, 300)
        };
    }

    private static ShipOrder Submit(BattleState state, ShipAction action)
    {
        var ship = state.Ships[0];
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId,
            ship.Id, Guid.NewGuid(), state.CurrentSnapshot.Tick + 1, action);
        var sink = state.Orders.Bind(ship.PlayerId);
        var receipt = sink.Submit(order);
        Assert.Equal(OrderStatus.Accepted, receipt.Status);
        Assert.Same(receipt, sink.Submit(order));
        return order;
    }

    [Fact]
    public void DistanceCheckPrecedesTankCheckAndIncludesBoundary()
    {
        foreach (var (width, reason) in new[]
        {
            (280d, OrderRejectionReason.TankFull),
            (Math.BitIncrement(280d), OrderRejectionReason.OutOfRange)
        })
        {
            var state = BattleState.ForReplay(Ready(width, 0));
            state.Orders.OpenTick(1);
            var order = Submit(state, new Refuel());
            var result = state.Advance(1);
            var refusal = Assert.Single(result.Events, e => e.OrderId == order.OrderId);
            Assert.Equal(BattleEventKind.OrderRejected, refusal.Kind);
            Assert.Equal(reason, refusal.Reason);
            Assert.Null(refusal.FuelTransferred);
            Assert.Equal(state.InitialSnapshot.Ships.AsSpan(), result.Ships.AsSpan());
            Assert.Equal(state.InitialSnapshot.Tanker, result.Tanker);
        }
    }

    [Fact]
    public void EmptyTankResumesContinuousMovementOnTheRefuellingTick()
    {
        var state = BattleState.ForReplay(Ready(300, 10));
        for (var tick = 1; tick <= 101; tick++)
            state.Advance(tick);
        var before = state.CurrentSnapshot;
        Assert.Equal(0, before.Ships[0].Fuel);
        Assert.Equal(140, before.Ships[0].X);
        Assert.Contains(before.Events, e => e.Reason == OrderRejectionReason.InsufficientFuel);
        state.Orders.OpenTick(102);
        var order = Submit(state, new Refuel());
        var result = state.Advance(102);
        Assert.Equal(before.Ships[0] with { Fuel = 29, X = 141 }, result.Ships[0]);
        Assert.Equal(270, result.Tanker!.Stock);
        Assert.Equal(30, Assert.Single(result.Events, e => e.OrderId == order.OrderId).FuelTransferred);
        Assert.Same(result, state.Advance(102));
        state.Orders.OpenTick(103);
        Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(order.PlayerId).Submit(order).Status);
        var next = state.Advance(103);
        Assert.Equal(270, next.Tanker!.Stock);
        Assert.Equal(28, next.Ships[0].Fuel);
        Assert.DoesNotContain(next.Events, e => e.Kind == BattleEventKind.ShipRefueled);
    }

    private sealed class LateRule(bool failTick) : ICommand
    {
        public bool Execute() => failTick ? throw new ApplicationException() : false;
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(false, true)]
    public void EmptyShipCanStartAndOnlyTechnicalFailureRollsBackTransfer(bool allowMove, bool failTick)
    {
        var ready = Ready();
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(),
            [new("late", 1, target => target.Speed == 50 && !allowMove
                ? new LateRule(failTick) : new CompositeCommand(), Writes: "late")], []);
        var state = BattleState.FromRules(ready, rules);
        for (var tick = 1; tick <= 100; tick++)
            state.Advance(tick);
        var before = state.CurrentSnapshot;
        var ship = before.Ships[0];
        Assert.Equal(0, ship.Fuel);
        Assert.Equal(0, ship.Speed);
        state.Orders.OpenTick(101);
        var start = Submit(state, new StartMove());
        var request = Submit(state, new Refuel());
        Submit(state, new Turn(180));
        if (failTick)
        {
            Assert.Throws<ApplicationException>(() => state.Advance(101));
            Assert.Same(before, state.CurrentSnapshot);
            Assert.Equal(before.Ships.AsSpan(), state.Ships.AsSpan());
            Assert.Equal(300, state.CurrentSnapshot.Tanker!.Stock);
            Assert.Equal(OrderStatus.Closed, state.Orders.Bind(request.PlayerId).Submit(request).Status);
            return;
        }
        var result = state.Advance(101);
        Assert.Equal(270, result.Tanker!.Stock);
        Assert.Equal(300, before.Tanker!.Stock);
        Assert.Equal(allowMove ? 29 : 30, result.Ships[0].Fuel);
        Assert.Equal(allowMove ? 160 : 165, result.Ships[0].X);
        Assert.Equal(allowMove ? 50 : 0, result.Ships[0].Speed);
        Assert.Equal(new[] { BattleEventKind.ShipTurned, BattleEventKind.ShipRefueled,
            allowMove ? BattleEventKind.MovementStarted : BattleEventKind.OrderRejected },
            result.Events.Take(3).Select(e => e.Kind));
        Assert.Equal(request.OrderId, result.Events[1].OrderId);
        Assert.Equal(start.OrderId, result.Events[2].OrderId);
    }

    [Fact]
    public void ReplayRequiresTheAgreedTankerAndRuleSettings()
    {
        var ready = Ready();
        var tanker = ready.Tanker!;
        foreach (var other in new TankerSnapshot?[] { null, tanker with { Stock = 299 }, tanker with { X = 1 } })
            Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(ready with { Tanker = other }));
        Assert.Throws<NotSupportedException>(() => BattleRules.Build(ready.Battle.SelectedProfile,
            new MotionCommands(), refuel: new RefuelSettings(300, 100, 31)));
    }
}
