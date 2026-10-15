using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;

namespace Example.Tribe;

/// <summary>
/// Content goes into the registry in the data stage (docs/remake/mods.md §6.3): defined once while the mods load,
/// in load order, then frozen and checksummed. The record types and kinds are the engine's, so a mod that only adds
/// a tribe needs no other mod; one that reads or changes the base game's entries requires core.game.
/// </summary>
public sealed class TribeMod : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(BaseKinds.Tribe, "example_vikings", new TribeDef { Name = "Wikinger" }, ctx.ModId);
}
