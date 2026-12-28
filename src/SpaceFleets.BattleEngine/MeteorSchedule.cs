using System;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleEngine;

// Stateless: the lane depends only on the world and the one-based wave number.
internal sealed class MeteorSchedule
{
    private const double Radius = 10;
    private readonly int period;

    internal MeteorSchedule(int period = 100)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(period);
        this.period = period;
    }

    internal void Validate(BattleWorldSettings field)
    {
        if (field.Width / 20 < Radius)
            throw new ArgumentException("The meteor lanes do not fit the field.", nameof(field));
    }

    internal (MeteorSnapshot Left, MeteorSnapshot Right)? At(BattleId battle, BattleWorldSettings field, int tick)
    {
        if (tick <= 0 || tick % period != 0)
            return null;

        var wave = tick / period;
        var lane = ((field.Seed + 4L * (wave - 1)) % 9 + 9) % 9;
        var left = field.Width * ((lane + 1) / 20.0);
        MeteorSnapshot Create(int index, double x) =>
            new(new MeteorId(battle, wave, index), x, field.Height, 270, 100, Radius);
        return (Create(0, left), Create(1, field.Width - left));
    }
}

internal sealed class SpawnMeteorsCommand(MeteorSchedule schedule, BattleId battle,
    BattleWorldSettings field, int tick, Action<MeteorSnapshot> spawn) : ICommand
{
    public bool Execute()
    {
        if (schedule.At(battle, field, tick) is { } pair)
        {
            spawn(pair.Left);
            spawn(pair.Right);
        }
        return true;
    }
}
