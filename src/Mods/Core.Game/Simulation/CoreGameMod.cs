using Core.Game.Properties;
using Sadk.Engine.Assets;
using Sadk.Engine.Data;
using Sadk.Engine.Lua;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;

namespace Core.Game;

/// <summary>
/// core.game, the base game as a mod (architecture §3, §8; mods.md §11a): it registers the <c>properties</c> library for
/// the data stage and a data stage that builds the registry from the player's installation by running the original's
/// property scripts, and the <c>txt</c> library for match scripts. Like every mod it can be switched off; without it there
/// is no game content.
/// </summary>
public class CoreGameMod : IMod
{
    /// <summary>
    /// The <c>properties</c> table of the data-stage state; attached to a database while core.game's data stage runs.
    /// </summary>
    public PropertiesLibrary Properties { get; } = new();

    /// <summary>
    /// The database of the last data stage: the create recording for the vocabulary replay, the singleton blocks.
    /// </summary>
    public PropertyDatabase? Database => Properties.Database;

    public void OnLoad(ModContext ctx)
    {
        ctx.AddLuaLibrary(LuaContext.DataStage, Properties);
        ctx.AddLuaLibrary(LuaContext.Match, new TxtLibrary(ctx.Text));
        ctx.AddDataStage(new CoreGameDataStage(this));
    }

    /// <summary>
    /// Lets go of the registry the database holds (mods.md §9.3: nothing outlives the set).
    /// </summary>
    public void OnUnload(ModContext ctx) => Properties.Detach();
}

/// <summary>
/// core.game's data stage (mods.md §6.3). Definitions: the kinds, the singleton blocks, then the property scripts.
/// Nothing the original keeps outside the property scripts is added (mods.md §8.3: no simulation value is known to
/// come from the settings XML; mods.md §13 item 7 is open).
/// </summary>
public class CoreGameDataStage : IDataStage
{
    readonly CoreGameMod mod;

    public CoreGameDataStage(CoreGameMod mod) => this.mod = mod;

    public void Definitions(DataStageContext ctx)
    {
        var factory = PropertyScripts.HostFactory
            ?? throw new InvalidOperationException("[seam] PropertyScripts.HostFactory is not set: no Lua host to run the property scripts");
        Define(mod, ctx.Registry, ctx.ModId, ctx.Vfs, ctx.Log, factory(ctx.Lua));
    }

    /// <summary>
    /// The whole definitions step with an explicit host (the tests run it on MoonSharp).
    /// </summary>
    public static PropertyDatabase Define(CoreGameMod mod, Registry registry, string modId, VirtualFileSystem vfs, ModLog log,
        IPropertyScriptHost host)
    {
        BaseKinds.Register(registry, modId);
        var db = new PropertyDatabase(registry, modId);
        mod.Properties.Attach(db);
        PropertyScripts.Run(vfs, log, db, host);
        log.Info($"property scripts: {db.Creates.Count} records created" +
                 (db.Unnamed.Count > 0 ? $", {db.Unnamed.Count} not named by a global" : ""));
        return db;
    }
}
