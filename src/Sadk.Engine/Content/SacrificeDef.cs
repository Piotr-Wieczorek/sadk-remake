using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// One effect of a sacrifice, <c>sf_addEffect(id, type, arg1, arg2, value)</c> (properties-data.md §2.7, §3.9): the
/// original's 16 bytes <c>{type, arg1, arg2, threshold}</c>, the threshold being the fifth argument read as a float and
/// truncated (S 0054f670). For <c>FunctionGoodExchange</c> (1001) <c>arg1</c> is a good id; <c>Good</c> holds it as a reference, so
/// it resolves like every other one and a mod can name a good by key.
/// </summary>
public sealed record SacrificeEffect(SacrificeEffectType Type, int Arg1, int Arg2, int Threshold)
{
    public Ref<GoodDef>? Good { get; init; }
}

/// <summary>
/// The goods an own <c>CornDoubleProduction</c> effect (12) of the sacrifice doubles: the remake's data form of the one good
/// id the original compares in code (<c>SacrificePlayerTableRef::GetEntryWithModifiers</c> S 00661c50 doubles a product slot
/// only when it holds <c>0x17626a03</c>, <c>corn</c>, S 00663450; quests-sacrifices-stats.md §3.2.5). A sacrifice without this
/// component doubles what the original doubles (core.game's good rule <c>DoubledByCornSacrifice</c>, attached to <c>corn</c>);
/// a sacrifice with it doubles exactly the goods listed here. That is how the refined mode lets the Egyptians' blessing
/// double their own grain (<c>egyptCorn</c>, which the original's test never matches). Filled by <c>sf_addDoubledGood</c>
/// (the remake's own binding) or by a C# data stage.
/// </summary>
public sealed class DoubledGoodsDef : ComponentDef
{
    /// <summary>
    /// The goods, in the order they were added, each once.
    /// </summary>
    public DefList<Ref<GoodDef>> Goods { get; } = new();

    /// <summary>
    /// The component of a sacrifice; null when the sacrifice has none (the original's rule applies).
    /// </summary>
    public static DoubledGoodsDef? Of(SacrificeDef sacrifice) => sacrifice.TryGet<DoubledGoodsDef>(out var d) ? d : null;
}

/// <summary>
/// <c>SacrificeProperty</c> (0xa4, ctor S 005567e0; properties-data.md §2.7), <c>sf_*</c>.
/// </summary>
public class SacrificeDef : Def
{
    string name = "unknown", gfxName = "unknown", buffGfxName = "unknown";
    int duration = 1, researchDuration, regenerationDelay = 1;
    SacrificeTarget target = SacrificeTarget.Owner;
    bool abortable = true, forCampaign;
    SacrificeCategory category = SacrificeCategory.Economic;

    /// <summary>
    /// <c>sf_setName</c>: text key stem, shared by tribe variants.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>sf_setGfxName</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// <summary>
    /// <c>sf_setBuffGfxName</c>.
    /// </summary>
    [Presentation]
    public string BuffGfxName { get => buffGfxName; set => Set(ref buffGfxName, value); }

    /// <summary>
    /// <c>sf_setDuration</c>: ticks; default 1.
    /// </summary>
    public int Duration { get => duration; set => Set(ref duration, value); }

    /// <summary>
    /// <c>sf_addCost</c>: goods to deliver to the temple; merging append, with the side effects of §3.2.
    /// </summary>
    public GoodAmountList Costs { get; } = new();

    /// <summary>
    /// <c>sf_addEffect</c>: plain append, applied in list order (§3.9).
    /// </summary>
    public DefList<SacrificeEffect> Effects { get; } = new();

    /// <summary>
    /// <c>sf_setTarget</c>. The original's ctor does not initialise it (S 005567e0 has no store to +0x7c); every shipped
    /// record sets it. The remake starts at <c>Owner</c> (0).
    /// </summary>
    public SacrificeTarget Target { get => target; set => Set(ref target, value); }

    /// <summary>
    /// <c>sf_setAbortable</c>; default true.
    /// </summary>
    public bool Abortable { get => abortable; set => Set(ref abortable, value); }

    /// <summary>
    /// <c>sf_setCategory</c>: the AI's trigger class; default <c>Economic</c>.
    /// </summary>
    public SacrificeCategory Category { get => category; set => Set(ref category, value); }

    /// <summary>
    /// <c>sf_setResearchDuration</c>: ticks; 0 = no research needed.
    /// </summary>
    public int ResearchDuration { get => researchDuration; set => Set(ref researchDuration, value); }

    /// <summary>
    /// <c>sf_setRegenerationDelay</c>: [known] simulation ticks counted from the end of the sacrifice
    /// (<c>RemoveSacrifice</c> S 006620a0 → <c>SacrificeRegenerations_Add</c> S 00662860 stores the tick, per owner and
    /// definition); while <c>(u32)(tick − endTick) &lt; (u32)delay</c> the owner can neither order (<c>CheckCanOrder</c>
    /// S 00561240, code 7) nor start (<c>CheckCanStart</c> S 00560f20) that definition at any building; the entry goes in
    /// <c>SacrificeRegenerations_RemoveExpired</c> S 00662720 each tick. Default 1 (ctor S 005567e0).
    /// </summary>
    public int RegenerationDelay { get => regenerationDelay; set => Set(ref regenerationDelay, value); }

    /// <summary>
    /// <c>sf_setForCampaign</c>.
    /// </summary>
    public bool ForCampaign { get => forCampaign; set => Set(ref forCampaign, value); }

    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        foreach (var e in Effects)
            if (e.Type == SacrificeEffectType.FunctionGoodExchange && e.Good is null)
                ctx.Error("a good exchange effect names no good");
    }
}
