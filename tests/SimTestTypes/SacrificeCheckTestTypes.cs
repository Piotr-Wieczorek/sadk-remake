using Core.Game.Sacrifices;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// A mod's <c>sacrifice.order</c> over core.game's: no sacrifice aimed at other players may be ordered (the mod's own code).
/// </summary>
[SlotImplementation]
public sealed class PeacefulSacrifices(ISacrificeOrderRule below) : SacrificeOrderLayer(below)
{
    /// <summary>The mod's refusal: above 100, apart from the base game's codes.</summary>
    public const int NoWar = 101;

    public override int CanOrder(in SacrificeOrderQuery q) => q.Def.Target == SacrificeTarget.Enemies ? NoWar : base.CanOrder(q);
}

/// <summary>
/// A mod's <c>sacrifice.start</c> over core.game's: an ordered sacrifice starts without its cost delivered (the rest of the
/// base game's tests stay).
/// </summary>
[SlotImplementation]
public sealed class FreeSacrifices(ISacrificeStartRule below) : SacrificeStartLayer(below)
{
    public override int CanStart(in SacrificeStartQuery q) => base.CanStart(q with { Paid = true });
}

/// <summary>
/// A mod's <c>sacrifice.abort</c> over core.game's: a building of the automatic class may cancel its order.
/// </summary>
[SlotImplementation]
public sealed class CancellableFlames(ISacrificeAbortRule below) : SacrificeAbortLayer(below)
{
    public override int CanAbortOrCancel(in SacrificeAbortQuery q) => base.CanAbortOrCancel(q with { Automatic = false });
}

/// <summary>
/// A mod's <c>sacrifice.research</c> over core.game's: no research can be started (a sacrifice that needs one and is not
/// researched answers 1, as while another research runs).
/// </summary>
[SlotImplementation]
public sealed class NoResearch(ISacrificeResearchRule below) : SacrificeResearchLayer(below)
{
    public override int ResearchState(in SacrificeResearchQuery q) =>
        q.Def.ResearchDuration > 0 && !q.Researched ? 1 : base.ResearchState(q);
}
