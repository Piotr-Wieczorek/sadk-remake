using Core.Game.AI.Economy;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <remarks>
/// <para>
/// The construction system's economy modules (ai-player.md §3.9, §3.15, §7; ConstructionSystem::Activate S 00592a20 and
/// ::Tick S 00592210): ForesterConstruction, ShipConstruction, ConstructionHunter and the sacrifice site planner.
/// </para>
/// </remarks>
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

    /// <summary>
    /// ForesterConstruction, ShipConstruction, ConstructionHunter, the sacrifice site.
    /// </summary>
    void CreateEconomyModules()
    {
        Forester = new ForesterConstruction(Player);
        Ships = new ShipConstruction(Player);
        Hunter = new ConstructionHunter(Player);
        SacrificeSite = new SacrificeSitePlanner(Player);
    }

    /// <summary>
    /// S 00592a20: ForesterConstruction (S 005a4010), ShipConstruction (S 005a5830), ConstructionHunter (S 005a5ec0) and the
    /// sacrifice site (S 005a1d10) activated; the first three are the first order owners (<see cref="RegisterOrderOwners"/>).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateEconomyModules()
    {
        Forester.Activate();
        Ships.Activate();
        Hunter.Activate();
        SacrificeSite.Activate();
    }

    void SaveForester(SaveWriter w) => Forester.Save(w);

    void LoadForester(SaveReader r) => Forester.Load(r);

    void SaveShips(SaveWriter w) => Ships.Save(w);

    void SaveHunter(SaveWriter w) => Hunter.Save(w);

    void SaveSacrificeSite(SaveWriter w) => SacrificeSite.Save(w);

    /// <summary>
    /// The version gates of <c>ConstructionSystem::Load</c> S 00592860: ShipConstruction from version 1, ConstructionHunter from
    /// 2, the sacrifice site from 4; a module the save does not hold is activated when the player is active.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    void LoadShipsHunterSacrifice(SaveReader r, int version, bool playerActive)
    {
        if (version >= 1) Ships.Load(r);
        else if (playerActive) Ships.Activate();
        if (version >= 2) Hunter.Load(r);
        else if (playerActive) Hunter.Activate();
        if (version >= 4) SacrificeSite.Load(r);
        else if (playerActive) SacrificeSite.Activate();
    }
}
