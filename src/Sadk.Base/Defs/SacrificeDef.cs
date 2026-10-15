using Sadk.Engine.Registry;

namespace Sadk.Base.Defs;

/// One effect of a sacrifice, `sf_addEffect(id, type, arg1, arg2, value)` (properties-data.md §2.7, §3.9): the
/// original's 16 bytes `{type, arg1, arg2, threshold}`, the threshold being the fifth argument read as a float and
/// truncated (S 0054f670). For `FunctionGoodExchange` (1001) `arg1` is a good id; `Good` holds it as a reference, so
/// it resolves like every other one and a mod can name a good by key.
public sealed record SacrificeEffect(SacrificeEffectType Type, int Arg1, int Arg2, int Threshold)
{
    public Ref<GoodDef>? Good { get; init; }
}

/// `SacrificeProperty` (0xa4, ctor S 005567e0; properties-data.md §2.7), `sf_*`.
public class SacrificeDef : Def
{
    string name = "unknown", gfxName = "unknown", buffGfxName = "unknown";
    int duration = 1, researchDuration, regenerationDelay = 1;
    SacrificeTarget target = SacrificeTarget.Owner;
    bool abortable = true, forCampaign;
    SacrificeCategory category = SacrificeCategory.Economic;

    /// `sf_setName`: text key stem, shared by tribe variants.
    public string Name { get => name; set => Set(ref name, value); }

    /// `sf_setGfxName`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }

    /// `sf_setBuffGfxName`.
    [Presentation]
    public string BuffGfxName { get => buffGfxName; set => Set(ref buffGfxName, value); }

    /// `sf_setDuration`: ticks; default 1.
    public int Duration { get => duration; set => Set(ref duration, value); }

    /// `sf_addCost`: goods to deliver to the temple; merging append, with the side effects of §3.2.
    public GoodAmountList Costs { get; } = new();

    /// `sf_addEffect`: plain append, applied in list order (§3.9).
    public DefList<SacrificeEffect> Effects { get; } = new();

    /// `sf_setTarget`. The original's ctor does not initialise it (S 005567e0 has no store to +0x7c); every shipped
    /// record sets it. The remake starts at `Owner` (0).
    public SacrificeTarget Target { get => target; set => Set(ref target, value); }

    /// `sf_setAbortable`; default true.
    public bool Abortable { get => abortable; set => Set(ref abortable, value); }

    /// `sf_setCategory`: the AI's trigger class; default `Economic`.
    public SacrificeCategory Category { get => category; set => Set(ref category, value); }

    /// `sf_setResearchDuration`: ticks; 0 = no research needed.
    public int ResearchDuration { get => researchDuration; set => Set(ref researchDuration, value); }

    /// `sf_setRegenerationDelay`: ticks before the sacrifice can be ordered again [inferred]; default 1.
    public int RegenerationDelay { get => regenerationDelay; set => Set(ref regenerationDelay, value); }

    /// `sf_setForCampaign`.
    public bool ForCampaign { get => forCampaign; set => Set(ref forCampaign, value); }

    public override void Validate(ValidationContext ctx)
    {
        base.Validate(ctx);
        foreach (var e in Effects)
            if (e.Type == SacrificeEffectType.FunctionGoodExchange && e.Good is null)
                ctx.Error("a good exchange effect names no good");
    }
}
