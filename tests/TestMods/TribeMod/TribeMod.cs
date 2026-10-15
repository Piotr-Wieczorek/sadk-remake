using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;

namespace TribeMod;

/// <summary>
/// A content mod in C# (docs/remake/mods.md §6.3, §7.1): a new tribe with the engine's definition type, and a change to
/// one of the original's tribes. The change needs core.game's content (its data stage defines the original's tribes),
/// so the mod requires core.game; the types are the engine's.
/// </summary>
public sealed class Entry : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(BaseKinds.Tribe, "tribemod_vikings", new TribeDef { Name = "Wikinger", MenuX = 3 }, ctx.ModId);

    public void Updates(DataStageContext ctx)
    {
        var first = ctx.Registry.Entries(BaseKinds.Tribe).First(e => e.Owner == "core.game");
        ((TribeDef)first.Definition).Name += " (changed by tribemod)";
    }
}
