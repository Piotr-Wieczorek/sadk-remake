using Sadk.Engine.Lua;
using Sadk.Engine.Registry;

namespace Sadk.Engine.Content.Properties;

/// <summary>
/// <c>sf_*</c>: sacrifices (properties-data.md §2.7, §3.2, §3.9).
/// </summary>
public partial class PropertiesLibrary
{
    SacrificeDef Sacrifice(LuaArgs a) => Rec<SacrificeDef>(BaseKinds.Sacrifice, a);

    /// <summary>
    /// S 0054f170; <c>Properties_CreateSacrificeProperty</c> S 00549d50.
    /// </summary>
    [LuaFunction("sf_create", Class = BindingClass.Data)]
    public LuaResult SfCreate(LuaArgs a) => Create<SacrificeDef>("sf_create", BaseKinds.Sacrifice, a, replace: true);

    /// <summary>
    /// <c>sf_createNamed(name)</c>: <c>sf_create</c> with the id derived from the name (lua.md §3.3).
    /// </summary>
    [LuaFunction("sf_createNamed", Class = BindingClass.Data)]
    public LuaResult SfCreateNamed(LuaArgs a) => CreateNamed<SacrificeDef>("sf_createNamed", BaseKinds.Sacrifice, a, replace: true);

    /// <summary>
    /// S 0054f260.
    /// </summary>
    [LuaFunction("sf_setName", Class = BindingClass.Data)]
    public LuaResult SfSetName(LuaArgs a)
    {
        Sacrifice(a).Name = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f330.
    /// </summary>
    [LuaFunction("sf_setGfxName", Class = BindingClass.Data)]
    public LuaResult SfSetGfxName(LuaArgs a)
    {
        Sacrifice(a).GfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f4d0.
    /// </summary>
    [LuaFunction("sf_setDuration", Class = BindingClass.Data)]
    public LuaResult SfSetDuration(LuaArgs a)
    {
        Sacrifice(a).Duration = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f520 (§3.2): <c>(sacrifice, good, n)</c> does three things, in this order:
    /// <list type="number">
    /// <item><description><c>{good, n}</c> into the sacrifice's costs (merging, S 005564c0);</description></item>
    /// <item><description><c>{good, 1}</c> into the costs of the good named by <c>GameConfig.sacrificeGoodId</c> (so that list counts the calls
    /// naming each good);</description></item>
    /// <item><description>when the cost good's arrangement group is not the good itself, <c>{group, 1}</c> into the same list.
    /// The sacrifice good and the cost good are read through the unchecked getter: both must exist (a Lua error here).</description></item>
    /// </list>
    /// </summary>
    [LuaFunction("sf_addCost", Class = BindingClass.Data)]
    public LuaResult SfAddCost(LuaArgs a)
    {
        var sacrifice = Sacrifice(a);
        var good = OptRefArg<GoodDef>(BaseKinds.Good, a, 1);
        int n = a.Int(2);
        var sacrificeGood = Db.GameConfig.SacrificeGood?.Entry?.Definition as GoodDef
            ?? throw new LuaBindingException($"sf_addCost: the sacrifice good {Db.GameConfig.SacrificeGood?.ToString() ?? "-1"} does not exist (cfg_setSacrificeGoodId)");
        var costGood = Db.Record<GoodDef>(BaseKinds.Good, a.Int(1));
        sacrifice.Costs.AddAmount(good, n);
        sacrificeGood.Costs.AddAmount(good, 1);
        var group = costGood.ArrangementGood;
        if (group is null || !group.SameTarget(Ref<GoodDef>.To(costGood.Entry!))) sacrificeGood.Costs.AddAmount(group, 1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f670 → <c>SacrificeProperty::AddEffect</c> S 005568d0: <c>(sacrifice, type, arg1, arg2, value)</c> appended as
    /// <c>{type, arg1, arg2, threshold}</c>, the fifth argument read as a float and truncated. For a good exchange (1001)
    /// <c>arg1</c> is a good, kept as a reference too.
    /// </summary>
    [LuaFunction("sf_addEffect", Class = BindingClass.Data)]
    public LuaResult SfAddEffect(LuaArgs a)
    {
        var s = Sacrifice(a);
        var type = (SacrificeEffectType)a.Int(1);
        int arg1 = a.Int(2);
        s.Effects.Add(new SacrificeEffect(type, arg1, a.Int(3), Truncate(a.Float(4)))
        {
            Good = type == SacrificeEffectType.FunctionGoodExchange ? Db.RefOrNone<GoodDef>(BaseKinds.Good, arg1) : null,
        });
        return Nothing;
    }

    /// <summary>
    /// <c>sf_addDoubledGood(sacrifice, good)</c>, the remake's own (no original binding): the good joins the goods the sacrifice's
    /// own <c>CornDoubleProduction</c> effect doubles (<see cref="DoubledGoodsDef"/>; the original doubles only the literal
    /// <c>corn</c>, S 00663450). The first call gives the sacrifice the component, from then on it doubles only the goods
    /// named; a good named twice is kept once. The good must exist.
    /// </summary>
    [LuaFunction("sf_addDoubledGood", Class = BindingClass.Data)]
    public LuaResult SfAddDoubledGood(LuaArgs a)
    {
        var s = Sacrifice(a);
        var good = RefArg<GoodDef>(BaseKinds.Good, a, 1);
        var doubled = DoubledGoodsDef.Of(s);
        if (doubled is null) s.Add(doubled = new DoubledGoodsDef());
        if (!doubled.Goods.Any(g => g.SameTarget(good))) doubled.Goods.Add(good);
        return Nothing;
    }

    /// <summary>
    /// S 0054f6f0.
    /// </summary>
    [LuaFunction("sf_setAbortable", Class = BindingClass.Data)]
    public LuaResult SfSetAbortable(LuaArgs a)
    {
        Sacrifice(a).Abortable = a.Bool(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f120.
    /// </summary>
    [LuaFunction("sf_setCategory", Class = BindingClass.Data)]
    public LuaResult SfSetCategory(LuaArgs a)
    {
        Sacrifice(a).Category = (SacrificeCategory)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f400.
    /// </summary>
    [LuaFunction("sf_setBuffGfxName", Class = BindingClass.Data)]
    public LuaResult SfSetBuffGfxName(LuaArgs a)
    {
        Sacrifice(a).BuffGfxName = a.String(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f740.
    /// </summary>
    [LuaFunction("sf_setRegenerationDelay", Class = BindingClass.Data)]
    public LuaResult SfSetRegenerationDelay(LuaArgs a)
    {
        Sacrifice(a).RegenerationDelay = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f790.
    /// </summary>
    [LuaFunction("sf_setTarget", Class = BindingClass.Data)]
    public LuaResult SfSetTarget(LuaArgs a)
    {
        Sacrifice(a).Target = (SacrificeTarget)a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f7e0: reads its arguments and calls an empty function; building dependences are discarded in the
    /// original (§2.7, §9), so nothing is stored. Never called by the shipped scripts.
    /// </summary>
    [LuaFunction("sf_addBuildingDependence", Class = BindingClass.Data)]
    public LuaResult SfAddBuildingDependence(LuaArgs a)
    {
        Sacrifice(a);
        return Nothing;
    }

    /// <summary>
    /// S 0054f830.
    /// </summary>
    [LuaFunction("sf_setResearchDuration", Class = BindingClass.Data)]
    public LuaResult SfSetResearchDuration(LuaArgs a)
    {
        Sacrifice(a).ResearchDuration = a.Int(1);
        return Nothing;
    }

    /// <summary>
    /// S 0054f880.
    /// </summary>
    [LuaFunction("sf_setForCampaign", Class = BindingClass.Data)]
    public LuaResult SfSetForCampaign(LuaArgs a)
    {
        Sacrifice(a).ForCampaign = a.Bool(1);
        return Nothing;
    }
}
