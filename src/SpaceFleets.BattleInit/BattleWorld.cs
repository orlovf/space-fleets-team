using System;
using System.Collections.Immutable;
using System.Globalization;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public readonly record struct ShipId(FleetId FleetId, int Number);

public sealed record ShipSnapshot(ShipId Id, PlayerId PlayerId, double X, double Y,
    double HeadingDegrees, double Speed, double Radius, bool IsActive, int? Fuel);

public sealed class BattleWorld
{
    private BattleWorld(BattleCreated battle, BattleSetupOptions options, ImmutableArray<ShipSnapshot> ships)
    {
        Battle = battle;
        Options = options;
        Ships = ships;
    }

    public BattleCreated Battle { get; }
    public BattleId BattleId => Battle.BattleId;
    public BattleSetupOptions Options { get; }
    public ImmutableArray<ShipSnapshot> Ships { get; }

    public static BattleWorld Create(BattleCreated battle, BattleSetupOptions options)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(options);
        BattleInitializer.Validate(battle);
        options.Validate();
        var fuel = InitialFuel(battle.SelectedProfile);
        var ships = ImmutableArray.CreateBuilder<ShipSnapshot>(2 * options.ShipsPerFleet);
        AddFleet(battle.Participants[0], options.SideInset, 0);
        AddFleet(battle.Participants[1], options.Width - options.SideInset, 180);
        return new BattleWorld(battle, options, ships.MoveToImmutable());

        void AddFleet(BattleParticipant owner, double x, double heading)
        {
            for (var number = 1; number <= options.ShipsPerFleet; number++)
                ships.Add(new ShipSnapshot(new ShipId(owner.FleetId, number), owner.PlayerId,
                    x, options.Row(number), heading, options.InitialSpeed, options.ShipRadius, true, fuel));
        }
    }

    private static int? InitialFuel(RuleProfile profile)
    {
        var rule = profile.Rules.SingleOrDefault(r => r.RuleId == "fuel");
        if (rule is null)
            return null;

        var capacity = rule.Parameters.SingleOrDefault(p => p.Name == "capacity");
        if (rule.Version != 1 || capacity is not { Unit: "units" } ||
            !int.TryParse(capacity.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var units))
            throw new ArgumentException("Expected fuel v1 with a nonnegative capacity in units.", nameof(profile));
        return units;
    }
}
