using Core.Game;
using Core.Game.Defs;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;

namespace Example.Tribe;

/// <summary>
/// Content goes into the registry in the data stage (docs/remake/mods.md §6.3): defined once while the mods load,
/// in load order, then frozen and checksummed. core.game defines its entries first (this mod requires it), so they can
/// be read and changed here as well.
/// </summary>
public sealed class TribeMod : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(BaseKinds.Tribe, "example_vikings", new TribeDef { Name = "Wikinger" }, ctx.ModId);
}
