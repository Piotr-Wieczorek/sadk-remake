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
/// property scripts through that API, registers the <c>txt</c> library for match scripts, and uses
/// whatever the registry holds. Like every mod it can be switched off; without it there is no game content.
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
        ctx.AddLoadCheck(new CoreGameLoadCheck());
        RegisterMapScripts(ctx.MapScripts);
    }

    /// <summary>
    /// What a map's C# script is compiled with from the base game (docs/remake/map-editor.md §6.2): the base game's namespaces
    /// and the simulation's as usings, and <see cref="MapScript.MapScript"/> as the base class with its triggers, whose methods a
    /// save names.
    /// </summary>
    public static void RegisterMapScripts(MapScriptSurface surface)
    {
        foreach (var space in new[]
                 {
                     "Core.Game", "Core.Game.Map", "Core.Game.MapScript", "Core.Game.Village", "Core.Game.Settlers", "Core.Game.Navy", "Core.Game.Sacrifices",
                     "Sadk.Engine.Simulation", "Sadk.Engine.Registry", "Sadk.Engine.Content",
                 })
            surface.AddUsing(space);
        surface.AddBaseClass(typeof(MapScript.MapScript),
            nameof(MapScript.MapScript.After), nameof(MapScript.MapScript.AfterTicks), nameof(MapScript.MapScript.Every),
            nameof(MapScript.MapScript.EveryTicks), nameof(MapScript.MapScript.When), nameof(MapScript.MapScript.On),
            nameof(MapScript.MapScript.Cancel), nameof(MapScript.MapScript.IsWaiting));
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
    /// The base names of the pieces a definition's data leaves to its type, written into the definitions of every mod
    /// (<see cref="WriteBaseNames"/>).
    /// </summary>
    public void FinalFixes(DataStageContext ctx) => WriteBaseNames(ctx.Registry);

    /// <summary>
    /// Writes the base game's piece names into the definitions that name none: a building type's work behaviour by its
    /// working mode (<see cref="Work.WorkBehaviourNames.WriteBaseNames"/>, <c>work.*</c>) and a good's settler class by its
    /// settler type (<see cref="Settlers.SettlerClassNames.WriteBaseNames"/>, <c>settler.*</c>). The engine holds no such list:
    /// after this every definition names the piece it runs, and the load checks the name as it checks a mod's
    /// (<see cref="Sadk.Engine.Simulation.SlotUses.Check"/>). The names enter the registry checksum (the maintainer,
    /// 2026-12-19: the checksum changes with 0.4.0; a save of an older version loads with the match identity's warning).
    /// </summary>
    public static void WriteBaseNames(Sadk.Engine.Registry.Registry registry)
    {
        Work.WorkBehaviourNames.WriteBaseNames(registry);
        Settlers.SettlerClassNames.WriteBaseNames(registry);
    }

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

/// <summary>
/// core.game's check of a loaded mod set (<see cref="ILoadCheck"/>): what its rules need of the definitions beyond a
/// registered name, the computer player profiles' tasks (<see cref="AI.AiTaskNames.Check"/>) and the goods' settler classes
/// (<see cref="Settlers.SettlerClassNames.Check"/>).
/// </summary>
public sealed class CoreGameLoadCheck : ILoadCheck
{
    public void Check(LoadCheckContext ctx) => Check(ctx.Registry, ctx.Simulation.Named, ctx.Problems);

    /// <summary>
    /// The checks over a registry and a set's pieces (a test's world built outside a mod set).
    /// </summary>
    public static void Check(Sadk.Engine.Registry.Registry registry, Sadk.Engine.Simulation.NamedImplementations named, Sadk.Engine.Diagnostics problems)
    {
        AI.AiTaskNames.Check(registry, named, problems);
        AI.Construction.AiOrderOwnerNames.Check(registry, named, problems);
        Settlers.SettlerClassNames.Check(registry, problems);
    }
}
