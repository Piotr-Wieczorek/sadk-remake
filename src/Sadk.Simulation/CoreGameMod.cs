using Core.Game.MapScript;
using Core.Game.Properties;
using Sadk.Engine.Assets;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Lua;
using Sadk.Engine.Mods;

namespace Core.Game;

/// <summary>
/// core.game, the base game as a mod (architecture §3, §8; mods.md §11a): its content and its logic. The record types,
/// the registry's kinds and the <c>properties</c> API are the engine's (<c>Sadk.Engine.Content</c>), so a mod that adds a
/// tribe needs no core.game; core.game fills the registry from the player's installation by running the original's
/// property scripts through that API, registers the <c>txt</c> library for match scripts, declares its match settings
/// (<see cref="CoreGameMatchSettings"/>), and uses whatever the registry holds. Like every mod it can be switched off; without it there is no game content.
/// </summary>
public class CoreGameMod : IMod
{
    /// <summary>
    /// The tables core.game gives every match state (lua.md §5, §6), in registration order: <c>txt</c>, <c>logic</c>,
    /// <c>gfx</c>, <c>menu</c>, <c>ui</c>. <c>Default</c> and the vocabulary's <c>properties</c> are installed by the map-script
    /// system itself.
    /// </summary>
    public static IReadOnlyList<LuaLibrary> MatchLibraries(Sadk.Engine.Text.TextService? text) => new LuaLibrary[]
    {
        new TxtLibrary(text), new LogicLibrary(), new GfxLibrary(), new MenuLibrary(), new UiLibrary(),
    };

    public void OnLoad(ModContext ctx)
    {
        foreach (var library in MatchLibraries(ctx.Text)) ctx.AddLuaLibrary(LuaContext.Match, library);
        ctx.AddDataStage(new CoreGameDataStage());
        ctx.AddSettingsStage(new CoreGameMatchSettings());
    }
}

/// <summary>
/// core.game's data stage (mods.md §6.3): in the definitions sub-stage, the original's property scripts, then the rules the
/// original's code ties to literal good ids (<see cref="Logic.GoodRulesDef.AttachOriginalRules"/>). Nothing the
/// original keeps outside the property scripts is added (mods.md §8.3: no simulation value is known to come from the
/// settings XML; mods.md §13 item 7 is open).
/// </summary>
public class CoreGameDataStage : IDataStage
{
    public void Definitions(DataStageContext ctx) => Define(ctx.Properties, ctx.Vfs, ctx.Log, ctx.ScriptHost);

    /// <summary>
    /// Runs the original's property scripts into a property database through a script host (the tests run it on
    /// MoonSharp); returns how many records they created.
    /// </summary>
    public static int Define(PropertyDatabase db, VirtualFileSystem vfs, ModLog log, IPropertyScriptHost host)
    {
        int before = db.Creates.Count;
        PropertyScripts.Run(vfs, log, db, host);
        foreach (int id in Logic.GoodRulesDef.AttachOriginalRules(db.Registry))
            log.Warning($"the property scripts created no good {(uint)id:x8}: its rule of the original's code is not attached");
        foreach (int id in AI.Economy.AiGoodRolesDef.AttachOriginalRoles(db.Registry))
            log.Warning($"the property scripts created no good {(uint)id:x8}: its role in the computer player's code is not attached");
        int created = db.Creates.Count - before;
        log.Info($"property scripts: {created} records created" +
                 (db.Unnamed.Count > 0 ? $", {db.Unnamed.Count} not named by a global" : ""));
        return created;
    }
}
