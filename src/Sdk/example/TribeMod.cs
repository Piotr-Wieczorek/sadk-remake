using Sadk.Engine.Content;
using Sadk.Engine.Data;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Example.Tribe;

/// <summary>
/// Content goes into the registry in the data stage (docs/remake/mods.md §6.3): defined once while the mods load,
/// in load order, then frozen and checksummed. The record types and kinds are the engine's, so a mod that only adds
/// a tribe needs no other mod; one that reads or changes the base game's entries requires core.game.
/// <para>
/// Its setting is declared by the attribute on the class: the settings stage runs before the data stage, which may read it
/// (<c>ctx.Settings.Get&lt;bool&gt;("example.tribe.startWithBoats")</c>). The section puts it on the Game tab of the options,
/// after the base game's rules; its label is the text key <c>!example.tribe.startWithBoats</c> where a text table has it, else
/// the description. The player's profile keeps its value once the player chooses one, even the default; until then it has
/// none, so a later version's other default reaches it.
/// </para>
/// </summary>
[OptionsSection("exampleTribe", Tab = "game")]
[StartupSetting("startWithBoats", Default = false, Section = "exampleTribe", Description = "The Vikings start with boats (an example setting)")]
public sealed class TribeMod : IMod, IDataStage
{
    public void OnLoad(ModContext ctx) => ctx.AddDataStage(this);

    public void Definitions(DataStageContext ctx) =>
        ctx.Registry.Define(BaseKinds.Tribe, "example_vikings", new TribeDef { Name = "Wikinger" }, ctx.ModId);
}
