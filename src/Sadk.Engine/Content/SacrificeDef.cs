using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// One effect of a sacrifice, <c>sf_addEffect(id, type, arg1, arg2, value)</c> (properties-data.md §2.7, §3.9): the
/// original's 16 bytes <c>{type, arg1, arg2, threshold}</c>, the threshold being the fifth argument read as a float and
/// truncated (S 0054f670). For <c>FunctionGoodExchange</c> (1001) <c>arg1</c> is a good id; <c>Good</c> holds it as a reference, so
/// it resolves like every other one and a mod can name a good by key.
/// </summary>
[ModApi]
public sealed record SacrificeEffect(SacrificeEffectType Type, int Arg1, int Arg2, int Threshold)
{
    public Ref<GoodDef>? Good { get; init; }
}

/// <summary>
/// <c>SacrificeProperty</c> (0xa4, ctor S 005567e0; properties-data.md §2.7), <c>sf_*</c>.
/// </summary>
[ModApi]
public class SacrificeDef : Def
{
    string name = "unknown", gfxName = "unknown", buffGfxName = "unknown", iconTexture = "", iconRegion = "", targetGroup = "";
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
    /// The sacrifice's own icon [the remake's own, for a sacrifice the original's <c>iconconfig.xml &lt;Sacrifices&gt;</c> has no
    /// entry for]: a texture as the layouts name one (<c>ui_buffs</c>, a file of <c>game/gfx/</c>; with an extension, such as a
    /// mod's <c>myicon.png</c>, the file itself), with <see cref="IconRegion"/>. Empty: the icon of <c>iconconfig.xml</c> by
    /// <see cref="Name"/>, as the original.
    /// </summary>
    [Presentation, OmitWhenEmpty]
    public string IconTexture { get => iconTexture; set => Set(ref iconTexture, value); }

    /// <summary>
    /// The icon's cell in <see cref="IconTexture"/>: <c>"x y width height"</c> in pixels, as <c>iconconfig.xml</c>'s <c>pos</c>
    /// and <c>size</c> (<c>"400 180 40 40"</c>, a cell of <c>ui_buffs</c> no original sacrifice uses).
    /// </summary>
    [Presentation, OmitWhenEmpty]
    public string IconRegion { get => iconRegion; set => Set(ref iconRegion, value); }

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
    /// The effects registered by name (remake addition, mods.md §14.4), after <see cref="Effects"/> and in their written order:
    /// each names an effect (<c>&lt;Effect use="alchemy.restoreDeposits" scope="territory"/&gt;</c>) that core.game or a mod
    /// registers under that name (core.game's <c>SacrificeEffectNames</c>), with the parameters the effect reads. The base game's
    /// effects are registered too (<c>sacrifice.soldierDamage</c>, read as <c>arg1</c>, <c>arg2</c>, <c>threshold</c>), so a
    /// definition may name one of them here as well.
    /// </summary>
    [OmitWhenEmpty]
    [SlotOf(SlotRegistries.SacrificeEffect, What = "sacrifice effect", Unknown = "the sacrifice effect {name}{at} is registered by no mod of the set",
        Problem = "sacrifice effect {name}: {problem}")]
    public DefList<SlotUse> NamedEffects { get; } = new();

    /// <summary>
    /// <c>sf_setTarget</c>. The original's ctor does not initialise it (S 005567e0 has no store to +0x7c); every shipped
    /// record sets it. The remake starts at <c>Owner</c> (0).
    /// </summary>
    public SacrificeTarget Target { get => target; set => Set(ref target, value); }

    /// <summary>
    /// The group of players a sacrifice aimed at others is aimed at [the remake's own, mod-surface.md A14]: a name a mod's
    /// <c>sacrifice.targets</c> rule reads (<c>"allies"</c>, <c>"everyone"</c>); empty, as every original sacrifice, for the
    /// original's groups of <see cref="Target"/>. core.game's rule does not read it.
    /// </summary>
    [OmitWhenEmpty]
    public string TargetGroup { get => targetGroup; set => Set(ref targetGroup, value); }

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
        {
            if (e.Type == SacrificeEffectType.FunctionGoodExchange && e.Good is null)
                ctx.Error("a good exchange effect names no good");
            // a percentage the modifier divides by or takes as a time factor (ApplyOwnEffect's minimum for the speeds, S 00663070;
            // ApplyHostileEffect's 1 / (a / 100) for the worker pause, S 006631e0): at 0 or below a production or an attack takes
            // no time, or a pause runs backwards
            if (e.Type is SacrificeEffectType.ProductionSpeed or SacrificeEffectType.ArcherAttackSpeed or SacrificeEffectType.WorkerPause
                && e.Arg1 <= 0)
                ctx.Error($"the {e.Type} effect's value (sf_addEffect's third argument) is {e.Arg1}: it must be above 0");
        }
    }
}
