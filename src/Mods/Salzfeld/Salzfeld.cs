using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Salzfeld;

/// <summary>
/// Picks the Salt Works' kind where it is placed. The build menu offers the landlocked Salt Works
/// (<c>salzfeld.saltworksLandlocked</c>, its water from the input stock); one placed where the coastal Salt Works'
/// placement rules allow it (<c>salzfeld.saltworks</c>: a shore within 6 cells of its flag, <c>placement.nearWater</c>) is
/// turned into that type at once, in the tick it was placed, so its site already is the coastal one. A building loaded
/// from a save keeps its type.
/// </summary>
[SimSystem("salzfeld.choose", After = "core.game.village", Before = "core.game.village.remakestate")]
public sealed class ChooseSaltWorks : SimSystem
{
    const string CoastalKey = "salzfeld.saltworks";
    const string LandlockedKey = "salzfeld.saltworksLandlocked";

    public override void Start(MatchSetup setup)
    {
        var coastal = World.Registry!.Get("building", CoastalKey);
        var village = World.System<VillageSystem>();
        On<BuildingAdded>(e =>
        {
            if (e.Reason != AddReason.Placed || e.Type?.Key != LandlockedKey) return;
            if (village.ById(e.Id) is not { } b) return;
            if (PlacementRules.Allow(World, coastal.As<BuildingDef>(), e.Cell, e.Owner))
                village.ChangeType(b, coastal);
        });
    }
}
