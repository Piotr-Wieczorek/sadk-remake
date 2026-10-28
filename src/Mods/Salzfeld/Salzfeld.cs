using Core.Game;
using Core.Game.Village;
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
public sealed class ChooseSaltWorks : GameSystem
{
    public override void Start(MatchSetup setup)
    {
        var coastal = World.Registry!.Building("salzfeld.saltworks");
        OnBuildingPlaced(b =>
        {
            if (b.Is("salzfeld.saltworksLandlocked") && coastal.RulesAllowAt(World, b.Cell, b.Owner))
                b.ChangeType(coastal);
        });
    }
}
