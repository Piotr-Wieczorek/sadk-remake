using Core.Game.AI.Streets;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

/// <remarks>
/// <para>
/// The street modules of the construction system (ai-player.md §3.7, §4 row 7, §7): StreetConstruction (+0xf8),
/// StreetOptimizer (+0x19c), StreetRouteOptimizer (+0x1b0).
/// </para>
/// </remarks>
public sealed partial class ConstructionSystem
{
    /// <summary>
    /// +0xf8: <c>NAI::StreetConstruction</c>.
    /// </summary>
    public StreetConstruction Streets { get; private set; } = null!;

    /// <summary>
    /// +0x19c: <c>NAI::StreetOptimizer</c>.
    /// </summary>
    public StreetOptimizer StreetOptimizer { get; private set; } = null!;

    /// <summary>
    /// +0x1b0: <c>NAI::StreetRouteOptimizer</c>.
    /// </summary>
    public StreetRouteOptimizer RouteOptimizer { get; private set; } = null!;

    /// <summary>
    /// The three modules with their constructor values (StreetConstruction S 005a33e4).
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void CreateStreetModules()
    {
        Streets = new StreetConstruction(Player);
        StreetOptimizer = new StreetOptimizer(Player);
        RouteOptimizer = new StreetRouteOptimizer(Player);
    }

    /// <summary>
    /// <c>ConstructionSystem::Activate</c> S 00592a20: StreetConstruction (S 005a1f10), StreetOptimizer (S 005a43e0),
    /// StreetRouteOptimizer (S 005a45e0) activated.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ActivateStreetModules()
    {
        Streets.Activate();
        StreetOptimizer.Activate();
        RouteOptimizer.Activate();
    }

    void SaveStreetConstruction(SaveWriter w) => Streets.Save(w);

    void LoadStreetConstruction(SaveReader r) => Streets.Load(r);

    void SaveStreetOptimizers(SaveWriter w)
    {
        StreetOptimizer.Save(w);
        RouteOptimizer.Save(w);
    }

    void LoadStreetOptimizers(SaveReader r)
    {
        StreetOptimizer.Load(r);
        RouteOptimizer.Load(r);
    }
}
