using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using TraitKindMod;

namespace TraitUserMod;

/// <summary>
/// Uses the kind <c>trait</c> of the mod it requires: defines <c>traituser.timid</c>, the opposite of that mod's
/// <c>traitkind.brave</c>, and in its updates makes the brave trait stronger, both typed (<see cref="Registry.Get{T}(string)"/>).
/// Its <c>defs/*.xml</c> (written by the test) add and change more.
/// </summary>
public sealed class Entry : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(TraitKindMod.Entry.Kind, "traituser.timid",
            new TraitDef { Strength = 2, Opposite = Ref<TraitDef>.ByKey("traitkind.brave") }, ctx.ModId);

    public void Updates(DataStageContext ctx) => ctx.Registry.Get<TraitDef>("traitkind.brave").Strength = 4;
}
