using System;
using System.Linq;
using SpaceFleets.Contracts;
using Xunit;

namespace SpaceFleets.BattleEngine.Tests;

public sealed class MissileCommandTests
{
    private static BattleReady Ready()
    {
        var source = BattleStateTests.CreateReady();
        return source with
        {
            Battle = source.Battle with { SelectedProfile = BattleRules.FuelMissilesProfile },
            Ships = [.. source.Ships.Select(s => s with { Fuel = 100, Missiles = 10 })]
        };
    }

    private static ShipOrder SubmitShot(BattleState state)
    {
        var ship = state.CurrentSnapshot.Ships[0];
        var tick = state.CurrentSnapshot.Tick + 1;
        var order = new ShipOrder(state.Ready.Battle.BattleId, ship.PlayerId, ship.Id.FleetId,
            ship.Id, Guid.NewGuid(), tick, new Fire());
        state.Orders.OpenTick(tick);
        var sink = state.Orders.Bind(ship.PlayerId);
        var receipt = sink.Submit(order);
        Assert.Equal(OrderStatus.Accepted, receipt.Status);
        Assert.Same(receipt, sink.Submit(order));
        Assert.Equal(OrderStatus.Conflict, sink.Submit(order with { Action = new Turn(90) }).Status);
        return order;
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(11)]
    public void EveryShipMustStartWithTheAgreedCapacity(int? count)
    {
        var ready = Ready();
        var altered = ready with { Ships = [ready.Ships[0], ready.Ships[1] with { Missiles = count }] };
        Assert.Throws<NotSupportedException>(() => BattleState.ForReplay(altered));
    }

    [Fact]
    public void DirectCommandsAndOverrideCannotBypassTheProfile()
    {
        var ready = Ready();
        Assert.Throws<NotSupportedException>(() => new BattleState(ready).Advance(1));
        Assert.Throws<NotSupportedException>(() => BattleRules.Build(ready.Battle.SelectedProfile,
            new MotionCommands(), missiles: new MissileSettings(20)));
        var forged = BattleRules.MissilesProfile with { Rules = [] };
        Assert.False(BattleRules.Supports(forged));
    }

    private sealed class CountingCommands : MotionCommands
    {
        internal int Calls { get; private set; }

        public override ICommand Fire(IWeapon target, RocketId id)
        {
            Calls++;
            return base.Fire(target, id);
        }
    }

    [Fact]
    public void DuplicateConflictAndEmptyMagazineNeverCreateExtraCommands()
    {
        var ready = Ready();
        var commands = new CountingCommands();
        var state = BattleState.FromRules(ready, BattleRules.Build(ready.Battle.SelectedProfile, commands));
        ShipOrder? previous = null;
        for (var tick = 1; tick <= 12; tick++)
        {
            var order = SubmitShot(state);
            if (previous is not null)
                Assert.Equal(OrderStatus.Accepted, state.Orders.Bind(previous.PlayerId).Submit(previous).Status);
            previous = order;
            var snapshot = state.Advance(tick);
            Assert.Same(snapshot, state.Advance(tick));
            Assert.Equal(Math.Min(tick, 10), commands.Calls);
            Assert.Equal(Math.Min(tick, 10), snapshot.Rockets.Length);
            Assert.Equal(Math.Max(10 - tick, 0), snapshot.Ships[0].Missiles);
            Assert.Equal(10, snapshot.Ships[1].Missiles);
            Assert.Equal(100 - tick, snapshot.Ships[0].Fuel);
            var result = Assert.Single(snapshot.Events, e => e.OrderId.HasValue);
            Assert.Equal(order.OrderId, result.OrderId);
            Assert.Equal(tick <= 10 ? BattleEventKind.ShipFired : BattleEventKind.OrderRejected, result.Kind);
            if (tick > 10)
                Assert.Equal(OrderRejectionReason.NoMissiles, result.Reason);
        }
        Assert.Equal(10, state.InitialSnapshot.Ships[0].Missiles);
    }

    private sealed class RefuseRocket : RocketFactory
    {
        public override RocketSnapshot? Create(RocketId id, IWeapon weapon) => null;
    }

    private sealed class RejectAfterDebit(FireContext context) : ICommand
    {
        public bool Execute()
        {
            Assert.NotNull(context.Weapon.Pending);
            Assert.Equal(9, context.Snapshot().Missiles);
            return false;
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void FactoryOrLateRuleRefusalDiscardsBothEffectsAndAllowsMovement(bool factoryRefusal)
    {
        var ready = Ready();
        ActionPart<FireContext> part = factoryRefusal
            ? new("factory", 0, c => new FireCommand(c.Weapon, c.Id, new RefuseRocket()), ReplacesBase: true)
            : new("late", 1, c => new RejectAfterDebit(c), Writes: "other");
        var rules = BattleRules.Build(ready.Battle.SelectedProfile, new MotionCommands(), [], [part]);
        var state = BattleState.FromRules(ready, rules);
        var order = SubmitShot(state);
        var snapshot = state.Advance(1);
        Assert.Empty(snapshot.Rockets);
        Assert.Empty(snapshot.RocketPaths);
        Assert.Equal(10, snapshot.Ships[0].Missiles);
        Assert.Equal(99, snapshot.Ships[0].Fuel);
        Assert.Equal(80.75, snapshot.Ships[0].X);
        Assert.Single(snapshot.Events, e => e.Kind == BattleEventKind.OrderRejected && e.OrderId == order.OrderId);
        Assert.DoesNotContain(snapshot.Events, e => e.Kind == BattleEventKind.ShipFired);
    }

    private sealed class FailMovement : MotionCommands
    {
        public override ICommand Move(IMovable target, BattleWorldSettings field) =>
            throw new ApplicationException("Movement failed after firing.");
    }

    [Fact]
    public void LaterMovementFailureRollsBackShotDebitAndEvents()
    {
        var ready = Ready();
        var state = BattleState.FromRules(ready, BattleRules.Build(ready.Battle.SelectedProfile, new FailMovement()));
        var order = SubmitShot(state);
        Assert.Throws<ApplicationException>(() => state.Advance(1));
        Assert.Same(state.InitialSnapshot, state.CurrentSnapshot);
        Assert.Equal(ready.Ships.AsSpan(), state.Ships.AsSpan());
        Assert.Empty(state.CurrentSnapshot.Rockets);
        Assert.Empty(state.CurrentSnapshot.Events);
        Assert.Equal(OrderStatus.Closed, state.Orders.Bind(order.PlayerId).Submit(order).Status);
    }
}
