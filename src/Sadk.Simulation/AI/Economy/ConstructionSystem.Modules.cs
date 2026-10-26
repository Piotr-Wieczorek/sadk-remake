using Core.Game.AI.Economy;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

// The construction system's economy modules (ai-player.md §3.9, §3.15, §7; ConstructionSystem::Activate S 00592a20 and
// ::Tick S 00592210): ForesterConstruction, ShipConstruction, ConstructionHunter and the sacrifice site planner.
public sealed partial class ConstructionSystem
{
    /// <summary>
    /// +0x158: ForesterConstruction.
    /// </summary>
    public ForesterConstruction Forester { get; private set; } = null!;

    /// <summary>
    /// +0x1e8: ShipConstruction.
    /// </summary>
    public ShipConstruction Ships { get; private set; } = null!;

    /// <summary>
    /// +0x228: ConstructionHunter.
    /// </summary>
    public ConstructionHunter Hunter { get; private set; } = null!;

    /// <summary>
    /// +0x274: the sacrifice site planner.
    /// </summary>
    public SacrificeSitePlanner SacrificeSite { get; private set; } = null!;

    partial void CreateEconomyModules()
    {
        Forester = new ForesterConstruction(Player);
        Ships = new ShipConstruction(Player);
        Hunter = new ConstructionHunter(Player);
        SacrificeSite = new SacrificeSitePlanner(Player);
    }

    /// <summary>
    /// S 00592a20: ForesterConstruction (S 005a4010), ShipConstruction (S 005a5830), ConstructionHunter (S 005a5ec0) and the
    /// sacrifice site (S 005a1d10) activated, then the first three registered as order owners in that order.
    /// </summary>
    partial void ActivateEconomyModules()
    {
        Forester.Activate();
        Ships.Activate();
        Hunter.Activate();
        SacrificeSite.Activate();
        RegisterOrderOwner(Forester);
        RegisterOrderOwner(Ships);
        RegisterOrderOwner(Hunter);
    }

    /// <summary>
    /// The economy rows of S 00592210: foresters every 3 ticks, ships every 673, the sacrifice site every 389.
    /// </summary>
    partial void UpdateEconomyModules(uint t)
    {
        if (t % 3 == 0) Forester.Update();
        if (t % 673 == 0) Ships.Update();
        if (t % 389 == 0) SacrificeSite.Update();
    }

    partial void WriteForester(ChecksumWriter w) => Forester.Write(w);

    partial void SaveForester(SaveWriter w) => Forester.Save(w);

    partial void LoadForester(SaveReader r) => Forester.Load(r);

    partial void SaveShips(SaveWriter w) => Ships.Save(w);

    partial void SaveHunter(SaveWriter w) => Hunter.Save(w);

    partial void SaveSacrificeSite(SaveWriter w) => SacrificeSite.Save(w);

    /// <summary>
    /// The version gates of <c>ConstructionSystem::Load</c> S 00592860: ShipConstruction from version 1, ConstructionHunter from
    /// 2, the sacrifice site from 4; a module the save does not hold is activated when the player is active.
    /// </summary>
    partial void LoadShipsHunterSacrifice(SaveReader r, int version, bool playerActive)
    {
        if (version >= 1) Ships.Load(r);
        else if (playerActive) Ships.Activate();
        if (version >= 2) Hunter.Load(r);
        else if (playerActive) Hunter.Activate();
        if (version >= 4) SacrificeSite.Load(r);
        else if (playerActive) SacrificeSite.Activate();
    }

    /// <summary>
    /// The end of <c>ConstructionSystem::Load</c> S 00592860 when the system is active: ForesterConstruction, ShipConstruction and
    /// ConstructionHunter registered as order owners, in that order.
    /// </summary>
    partial void RegisterEconomyOwners()
    {
        RegisterOrderOwner(Forester);
        RegisterOrderOwner(Ships);
        RegisterOrderOwner(Hunter);
    }

    partial void WriteShipHunterSacrifice(ChecksumWriter w)
    {
        Ships.Write(w);
        Hunter.Write(w);
        SacrificeSite.Write(w);
    }
}
