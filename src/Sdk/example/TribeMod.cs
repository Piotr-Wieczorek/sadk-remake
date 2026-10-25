using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;

namespace Example.Tribe;

/// <summary>
/// Content goes into the registry in the data stage (docs/remake/mods.md §6.3): defined once while the mods load,
/// in load order, then frozen and checksummed. The record types and kinds are the engine's, so a mod that only adds
/// a tribe needs no other mod; one that reads or changes the base game's entries requires core.game.
/// </summary>
public sealed class TribeMod : IMod, IDataStage, ISettingsStage
{
    public void OnLoad(ModContext ctx)
    {
        ctx.AddSettingsStage(this);
        ctx.AddDataStage(this);
    }

    /// <summary>
    /// The settings stage runs before the data stage. The section puts the setting on core.game's GAME tab of the options
    /// (on a tab of this mod's own without core.game); its label is the text key <c>!example.tribe.startWithBoats</c> where a text
    /// table has it, else the description.
    /// </summary>
    public void Declare(ModSettings s)
    {
        s.Section("exampleTribe", tab: "game");
        s.Bool("startWithBoats", false, SettingScope.Startup, "The Vikings start with boats (an example setting)");
    }

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(BaseKinds.Tribe, "example_vikings", new TribeDef { Name = "Wikinger" }, ctx.ModId);
}
