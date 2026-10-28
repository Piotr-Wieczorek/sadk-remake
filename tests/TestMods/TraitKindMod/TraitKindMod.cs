using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;

namespace TraitKindMod;

/// <summary>
/// A settler's trait, the definition of the kind <c>trait</c> this mod brings: a strength and the trait it is the opposite of.
/// </summary>
public sealed class TraitDef : Def
{
    int strength = 1;
    Ref<TraitDef>? opposite;

    public int Strength { get => strength; set => Set(ref strength, value); }

    public Ref<TraitDef>? Opposite { get => opposite; set => Set(ref opposite, value); }
}

/// <summary>
/// Defines the kind <c>trait</c> and its first entry, <c>traitkind.brave</c>, in its definitions sub-stage, before the mods
/// that require it define theirs.
/// </summary>
public sealed class Entry : IMod, IDataStage
{
    public const string Kind = "trait";

    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx)
    {
        ctx.Registry.DefineKind<TraitDef>(Kind, ctx.ModId);
        ctx.Registry.Define(Kind, "traitkind.brave", new TraitDef { Strength = 1 }, ctx.ModId);
    }
}
