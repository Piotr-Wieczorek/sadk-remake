using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;

namespace VikingsMod;

/// <summary>
/// A tribe in C#, through the engine's property database (<c>CreateNamed</c>), without core.game: a mod needs nothing but
/// the engine to add a tribe.
/// </summary>
public sealed class Entry : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx)
    {
        int id = ctx.Properties.CreateNamed<TribeDef>("tp_createNamed", BaseKinds.Tribe, "vikings", replace: true);
        ctx.Registry.GetById(BaseKinds.Tribe, id).As<TribeDef>().Name = "Wikinger";
    }
}
