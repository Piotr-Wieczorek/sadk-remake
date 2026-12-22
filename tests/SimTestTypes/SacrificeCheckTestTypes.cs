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

    /// <summary>Its text key (the test's text tables have none: shown as the key).</summary>
    public const string NoWarText = "!test.sacrifice.noWar";

    public override int CanOrder(in SacrificeOrderQuery q) => q.Def.Target == SacrificeTarget.Enemies ? NoWar : base.CanOrder(q);

    public override string? RefusalText(int code) => code == NoWar ? NoWarText : base.RefusalText(code);
}

/// <summary>
/// A mod's <c>sacrifice.start</c> over core.game's: an ordered sacrifice the base game would start is held with the mod's own
/// code and its text; the layer names a text for the base game's code 3 too, which the system does not take (the original's
/// codes keep their texts).
/// </summary>
[SlotImplementation]
public sealed class HeldSacrifices(ISacrificeStartRule below) : SacrificeStartLayer(below)
{
    public const int Held = 102;

    public const string HeldText = "!test.sacrifice.held";

    public override int CanStart(in SacrificeStartQuery q) => base.CanStart(q) is var code && code == 0 ? Held : code;

    public override string? RefusalText(int code) => code switch
    {
        Held => HeldText,
        3 => "!test.sacrifice.goodsMissing",
        _ => base.RefusalText(code),
    };
}

/// <summary>
/// A mod's <c>sacrifice.start</c> that holds an ordered sacrifice the base game would start with a code of its own and names
/// no text for it.
/// </summary>
[SlotImplementation]
public sealed class MuteSacrifices(ISacrificeStartRule below) : SacrificeStartLayer(below)
{
    public const int Held = 103;

    public override int CanStart(in SacrificeStartQuery q) => base.CanStart(q) is var code && code == 0 ? Held : code;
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
