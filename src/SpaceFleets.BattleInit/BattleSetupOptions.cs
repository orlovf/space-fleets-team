using SpaceFleets.Contracts;

namespace SpaceFleets.BattleInit;

public sealed record BattleSetupOptions(
    double Width = 1000,
    double Height = 600,
    int ShipsPerFleet = 3,
    Formation Formation = Formation.Mirror,
    double SideInset = 150,
    double InitialSpeed = 0,
    double ShipRadius = 20,
    int Seed = 0)
{
    public BattleWorldSettings ToSettings() =>
        new(Width, Height, ShipsPerFleet, Formation, SideInset, InitialSpeed, ShipRadius, Seed);
}
