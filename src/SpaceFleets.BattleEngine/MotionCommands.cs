using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

public interface ICommand
{
    bool Execute();
    // Read only after Execute returns false.
    OrderRejectionReason RejectionReason => OrderRejectionReason.CommandRejected;
}

public interface IRotatable
{
    double HeadingDegrees { get; set; }
}

public interface IDrive
{
    double Speed { get; set; }
}

public sealed class TurnCommand(IRotatable target, int deltaDegrees) : ICommand
{
    public bool Execute()
    {
        if (deltaDegrees is 0 or < -180 or > 180 || !double.IsFinite(target.HeadingDegrees))
            return false;

        var heading = (target.HeadingDegrees + deltaDegrees) % 360;
        target.HeadingDegrees = heading < 0 ? heading + 360 : heading;
        return true;
    }
}

public sealed class StartMoveCommand(IDrive target) : ICommand
{
    public OrderRejectionReason RejectionReason => OrderRejectionReason.AlreadyMoving;

    public bool Execute()
    {
        if (target.Speed != 0)
            return false;
        target.Speed = 50;
        return true;
    }
}

// Each sequence operates on one disposable action draft. The caller commits only on success.
public sealed class CompositeCommand(params ICommand[] commands) : ICommand
{
    public OrderRejectionReason RejectionReason { get; private set; }

    public bool Execute()
    {
        foreach (var command in commands)
        {
            if (!command.Execute())
            {
                RejectionReason = command.RejectionReason;
                return false;
            }
        }
        return true;
    }
}

// A battle may supply its own factory and wrap the base commands in rule-specific sequences.
public class MotionCommands
{
    public static RuleProfile BasicProfile { get; } = new(new RuleProfileKey("basic", 2), 2, 1200, []);

    private readonly RocketFactory rockets = new();
    public virtual ICommand Fire(IWeapon target, RocketId id) => new FireCommand(target, id, rockets);
    public virtual ICommand Turn(IRotatable target, int deltaDegrees) => new TurnCommand(target, deltaDegrees);
    public virtual ICommand StartMove(IDrive target) => new StartMoveCommand(target);
    public virtual ICommand Move(IMovable target, BattleWorldSettings field) =>
        new MoveCommand(target, field.Width, field.Height, BattleState.TickSeconds);
}
