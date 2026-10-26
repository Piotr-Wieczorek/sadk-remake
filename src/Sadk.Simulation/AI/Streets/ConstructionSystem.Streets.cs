using Core.Game.AI.Streets;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Construction;

// The street modules of the construction system (ai-player.md §3.7, §4 row 7, §7): StreetConstruction (+0xf8),
// StreetOptimizer (+0x19c), StreetRouteOptimizer (+0x1b0).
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
    /// </summary>
    partial void CreateStreetModules()
    {
        Streets = new StreetConstruction(Player);
        StreetOptimizer = new StreetOptimizer(Player);
        RouteOptimizer = new StreetRouteOptimizer(Player);
    }

    /// <summary>
    /// <c>ConstructionSystem::Activate</c> S 00592a20: StreetConstruction (S 005a1f10), StreetOptimizer (S 005a43e0),
    /// StreetRouteOptimizer (S 005a45e0) activated.
    /// </summary>
    partial void ActivateStreetModules()
    {
        Streets.Activate();
        StreetOptimizer.Activate();
        RouteOptimizer.Activate();
    }

    /// <summary>
    /// <c>ConstructionSystem::Tick</c> S 00592210: StreetConstruction every 7, StreetOptimizer every 67, StreetRouteOptimizer
    /// every 37 (the two optimisers test their profile switches themselves), in this order.
    /// </summary>
    partial void UpdateStreets(uint t)
    {
        if (t % 7 == 0) Streets.Update();
        if (t % 67 == 0) StreetOptimizer.Update();
        if (t % 37 == 0) RouteOptimizer.Update();
    }

    partial void WriteStreetConstruction(ChecksumWriter w) => Streets.Write(w);

    partial void SaveStreetConstruction(SaveWriter w) => Streets.Save(w);

    partial void LoadStreetConstruction(SaveReader r) => Streets.Load(r);

    partial void SaveStreetOptimizers(SaveWriter w)
    {
        StreetOptimizer.Save(w);
        RouteOptimizer.Save(w);
    }

    partial void LoadStreetOptimizers(SaveReader r)
    {
        StreetOptimizer.Load(r);
        RouteOptimizer.Load(r);
    }

    partial void WriteStreetOptimizers(ChecksumWriter w)
    {
        StreetOptimizer.Write(w);
        RouteOptimizer.Write(w);
    }
}
