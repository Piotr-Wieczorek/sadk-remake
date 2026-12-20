using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>map.siteTest</c> layer (SiteTestTests): territory buildings may stand next to each other (the military
/// spacing of S 0052dc30 waived), everything else as below.
/// </summary>
[SlotImplementation]
public sealed class CloseTowersSiteTest(ISiteTestRule below) : SiteTestLayer(below)
{
    public override bool Waives(in SiteTestQuery q) => q.Test == SiteTests.MilitarySpacing || base.Waives(q);
}

/// <summary>
/// A <c>map.siteTest</c> layer that forwards every question (SiteTestTests): the answers must be the original's.
/// </summary>
[SlotImplementation]
public sealed class ForwardingSiteTest(ISiteTestRule below) : SiteTestLayer(below);
