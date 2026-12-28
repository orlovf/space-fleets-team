using System;
using System.Collections.Immutable;
using System.Linq;
using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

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
        var settings = options.ToSettings();
        settings.Validate();
        var fuel = InitialFuel(battle.SelectedProfile);
        var missiles = InitialMissiles(battle.SelectedProfile);
        var ships = ImmutableArray.CreateBuilder<ShipSnapshot>(2 * options.ShipsPerFleet);
        AddFleet(battle.Participants[0], options.SideInset, 0);
        AddFleet(battle.Participants[1], options.Width - options.SideInset, 180);
        return new BattleWorld(battle, options, ships.MoveToImmutable());

        void AddFleet(BattleParticipant owner, double x, double heading)
        {
            for (var number = 1; number <= options.ShipsPerFleet; number++)
                ships.Add(new ShipSnapshot(new ShipId(owner.FleetId, number), owner.PlayerId,
                    x, settings.Row(number), heading, options.InitialSpeed, options.ShipRadius, true, fuel)
                {
                    Missiles = missiles
                });
        }
    }

    private static int? InitialFuel(RuleProfile profile)
    {
        var rule = profile.Rules.SingleOrDefault(r => r.RuleId == "fuel");
        return rule is null ? null : FuelSettings.ReadCapacity(rule);
    }

    private static int? InitialMissiles(RuleProfile profile)
    {
        var rule = profile.Rules.SingleOrDefault(r => r.RuleId == "missiles");
        return rule is null ? null : MissileSettings.Parse(rule).Capacity;
    }
}
