using System.Runtime.CompilerServices;
using Core.Game.Map;
using Core.Game.Properties;
using Core.Game.Sacrifices;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Lua;
using Sadk.Engine.Simulation;
using Sadk.Formats.Install;

namespace Core.Game.MapScript;

/// <summary>
/// Step 23: the map script (lua-runtime.md §4; docs/remake/lua.md §4). One Lua state per world, made in the world build's
/// <see cref="WorldBuildPhase.MapScript"/> phase (<c>GameScript_InitMapScript</c> S 005b2720, <c>GameScript_LoadMapScript</c>
/// S 005b1fe0): the original's libraries in the <c>original</c> profile, the property scripts' vocabulary replayed, then
/// the script's top-level chunk, before any player exists. <c>onStarted()</c> runs in <see cref="WorldBuildPhase.Started"/>
/// (<c>GameScript_CallOnStarted</c> S 005b2220), <c>onLoaded()</c> in <see cref="WorldBuildPhase.Loaded"/> (S 005b2180), both
/// with the tick counter at −1; <c>onLogicTick(tick)</c> as the last step of every tick (<c>GameScript_CallOnLogicTick</c>
/// S 005b20d0), part of the deterministic tick: it may change the simulation and draw random numbers.
/// <para>
/// A map whose script is C# has one object of its class in place of the Lua state (<see cref="MapScript"/>,
/// <c>MapScriptSystem.Code.cs</c>), called at the same places.
/// </para>
/// <para>
/// The system also holds the script-owned state the original saves (<c>GameScript_Store</c> S 005b0f30): the flag that
/// gates the button events, the script path, the <c>sd_</c> store (<see cref="Data"/>) and the 40 quest slots
/// (<see cref="Quests"/>; slot 0 is also the victory code's). A world without a script keeps the store empty and the slots
/// for the victory code.
/// </para>
/// <para>
/// Errors follow the original (lua-runtime.md §3.4): every call is protected, an error aborts the callback at the failing
/// statement, the effects before it stay, the next call starts normally. The original discards the message; the remake logs
/// it (<see cref="MapScriptSource.Log"/>) and reports each distinct one once (<see cref="ScriptReport"/>).
/// </para>
/// </summary>
[SimSystem("core.game.mapscript", After = "core.game.victory")]
public sealed partial class MapScriptSystem : SimSystem, ISacrificeScript, IMapScriptView
{
    static readonly ConditionalWeakTable<LuaState, MapScriptSystem> ByState = new();

    readonly HashSet<string> reported = new(StringComparer.Ordinal);
    readonly List<string> reports = new();
    MapScriptSource? source;
    BareNameIndex? files;

    /// <summary>
    /// The map script's state, null without a script.
    /// </summary>
    public LuaState? Lua { get; private set; }

    /// <summary>
    /// <c>g_GameScript_MapScriptPath</c>: the map script's path in the original's form (<see cref="OriginalScriptPath"/>, for
    /// example <c>[data]\maps\campaignMaps\C01.lua</c>), set when a script was found (<c>GameScript_LoadMapScript</c>
    /// S 005b1fe0); empty = no map script, which every engine callback and <c>sd_setValue</c> test (S 0087e964). Saved, not read
    /// back (the load finds the script again from the map); the script runs under its own name (<c>MapScriptFile.Name</c>).
    /// </summary>
    public string ScriptPath { get; private set; } = "";

    /// <summary>
    /// A map script runs.
    /// </summary>
    public bool HasScript => code is not null || (Lua is not null && ScriptPath.Length > 0);

    /// <summary>
    /// Flag S 0088b314: set from <c>GameScript_InitMapScript</c> to <c>GameScript_DestroyMapScript</c>; gates the button events
    /// (lua-runtime.md §4.4); saved.
    /// </summary>
    public bool EventsEnabled { get; private set; }

    /// <summary>
    /// <c>g_GameScript_ScriptData</c> (S 0088b340): the <c>sd_</c> store, string → int32, in byte-wise key order (the keys are
    /// Latin-1, so ordinal order is byte order). Emptied by the world build (<c>GameScript_InitMapScript</c>).
    /// </summary>
    public SortedDictionary<string, int> Data { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The 40 quest slots (<c>NLogic::Quests</c>).
    /// </summary>
    public QuestSlots Quests { get; } = new();

    /// <summary>
    /// What the host reported, in order: script errors (each distinct message once) and the script calls it does not
    /// provide yet (each binding once).
    /// </summary>
    public IReadOnlyList<string> Reports => reports;

    /// <summary>
    /// The script's errors so far (every occurrence).
    /// </summary>
    public int ErrorCount => codeErrors + (Lua?.ErrorCount ?? 0);

    IReadOnlyDictionary<string, int> IMapScriptView.ScriptData => Data;

    IReadOnlyList<QuestChanged> IMapScriptView.Quests => Quests.All.Where(slot => slot.InUse).Select(slot => slot.ToEvent()).ToArray();

    /// <summary>
    /// The system of the world whose script runs in a state; bindings reach their world through it. A Lua error when the
    /// state belongs to no world (a binding called from another context).
    /// </summary>
    public static MapScriptSystem Of(LuaState state) =>
        ByState.TryGetValue(state, out var system) ? system : throw new LuaBindingException("this state runs no map script of a world");

    /// <summary>
    /// <c>NLogic::System::InitSubsystems</c> resets the quests (<c>Quests::Reset</c>); <c>GameScript_InitMapScript</c> empties the
    /// store and sets the event flag.
    /// </summary>
    public override void Start(MatchSetup setup)
    {
        Quests.Reset();
        Data.Clear();
        EventsEnabled = true;
    }

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        switch (phase)
        {
            case WorldBuildPhase.MapScript when build.Script is { Code: not null } script:
                if (build.Setup.RunsMapScript) LoadCode(script);
                break;
            case WorldBuildPhase.MapScript when build.Script is { Script: { } chunk } script:
                Load(script, chunk);
                break;
            case WorldBuildPhase.Started:
                CallIfDefined("onStarted");
                break;
            case WorldBuildPhase.Loaded:
                CallIfDefined("onLoaded");
                break;
        }
    }

    /// <summary>
    /// <c>onLogicTick(tick)</c> with the tick just executed (0 for the first).
    /// </summary>
    public override void Update() => CallIfDefined("onLogicTick", World.Tick);

    /// <summary>
    /// <c>sacrifice_execute(definition id)</c> (<c>GameScript_CallSacrificeExecute</c> S 005b2410), for effect 1006.
    /// </summary>
    public void SacrificeExecute(int definitionId) => CallIfDefined("sacrifice_execute", definitionId);

    /// <summary>
    /// Calls a global function of the map script with numbers, strings or booleans as arguments, as the original's
    /// <c>CallGlobal</c> does, when a script runs and the function exists (the original's protected call of a missing
    /// function fails silently, lua-runtime.md §3.4). False when nothing was called or the call raised an error.
    /// </summary>
    public bool CallIfDefined(string name, params object?[] args)
    {
        if (compiled is not null) return CallCode(name, args);
        if (!HasScript || !Lua!.HasFunction(name)) return false;
        return Lua.Call(name, args).Ok;
    }

    /// <summary>
    /// The script callbacks the UI raises (lua-runtime.md §4.3, §4.4; the command <see cref="ScriptCallback"/>): the
    /// button events only while the event flag is set.
    /// </summary>
    public static bool IsUiCallback(string name) =>
        name is "createQuestUi" or "destroyQuestUi" or "quest_cinematicDone"
        || name.EndsWith("_isClicked", StringComparison.Ordinal) || name.EndsWith("_isPressed", StringComparison.Ordinal);

    /// <summary>
    /// The first active slot with a local human (kind 2), slot 0 when there is none (<c>PlayerTable::FindLocalPlayer</c>
    /// S 005bdda0): the player of <c>logic.pl_getUser()</c>, of the quest messages and of the victory code's quest 0.
    /// </summary>
    public int LocalPlayer
    {
        get
        {
            if (!World.TryGetSystem<PlayerTable>(out var table)) return 0;
            for (int i = 0; i < PlayerTable.SlotCount; i++)
                if (table[i].Active && table[i].Kind == SlotKind.LocalHuman) return i;
            return 0;
        }
    }

    /// <summary>
    /// Reports a line once (<see cref="Reports"/>, <see cref="ScriptReport"/>, the log).
    /// </summary>
    public void ReportOnce(string key, string message)
    {
        if (!reported.Add(key)) return;
        reports.Add(message);
        World.Emit(new ScriptReport(message));
        source?.Log?.Invoke($"map script: {message}");
    }

    /// <summary>
    /// Writes a line to the script's log (<see cref="MapScriptSource.Log"/>).
    /// </summary>
    public void Log(string line) => source?.Log?.Invoke($"map script: {line}");

    void Load(MapScriptSource script, MapScriptFile chunk)
    {
        source = script;
        var lua = LuaState.Create(LuaContext.Match, LuaProfile.Original, script.Support.Libraries, OnLuaLog,
            unchecked((int)World.Setup.GameSeed));
        ByState.Add(lua, this);
        Lua = lua;
        ReplayVocabulary(lua, script);
        files = new BareNameIndex(script.Files.EnumerateFiles().Select(e => e.Path).Concat(script.PackageFiles.Select(f => f.Name)));
        lua.Install(new DefaultLibrary());
        var info = World.TryGetSystem<MapSystem>(out var map) ? map.Info : null;
        ScriptPath = OriginalScriptPath(info?.MapType ?? World.Setup.MapType, World.Setup.MapType, info?.Name ?? "");
        lua.RunChunk(chunk.Code, chunk.Name);
    }

    /// <summary>
    /// The map script's path as <c>GameFile_LoadMap</c> S 005aa7b0 builds it: the map path (<c>MapPath::CtorWithFileName</c>
    /// S 0052c880) of the type stored in the map (<c>MapInfo+0x1d0</c>, <paramref name="storedType"/>), or of the load request's
    /// type (<paramref name="requestType"/>) when the stored one is a save's (10, 0x6e) or the request's is 1, and the map's name
    /// (<c>MapInfo+0x24</c>), everything from its last <c>.</c> replaced by <c>.lua</c>. The map path is the type's folder
    /// (<c>MapPath::BuildDirectory</c> S 0052c320, <c>MapPath_GetDataSubdir</c> S 0052c100), the name and the type's extension
    /// (<c>MapPath_GetFileExtension</c> S 0052c1b0).
    /// <para>
    /// [TODO] S 0052c320: the types 3, 0x67 (the player's maps) and 10, 0x6e (saves) lie in the player's documents folder
    /// (<c>Sys_GetMyDocumentsPath</c>), which is outside the simulation: the remake writes it empty
    /// (<c>\SAdK\maps\</c>, <c>\SAdK\saves\</c>). No start path stores these types in a map [inferred]. [deviation: crash]
    /// S 0052c880: a type without an extension (none of <see cref="MapTypes"/>) would make the original append a null string;
    /// the remake appends none.
    /// </para>
    /// </summary>
    public static string OriginalScriptPath(int storedType, int requestType, string name)
    {
        int type = storedType is 10 or MapTypes.Save || requestType == MapTypes.Campaign ? requestType : storedType;
        string folder = type switch
        {
            MapTypes.FreeGame or MapTypes.FreeGameAlias => @"[data]\maps\freeGameMaps\",
            MapTypes.Campaign or MapTypes.CampaignA2m => @"[data]\maps\campaignMaps\",
            MapTypes.Tutorial or MapTypes.TutorialAlias => @"[data]\maps\tutorialMaps\",
            MapTypes.UserMap or MapTypes.UserMapAlias => @"\SAdK\maps\",
            10 or MapTypes.Save => @"\SAdK\saves\",   // 10: the .sav type (S 0052c1b0)
            _ => "",
        };
        string extension = type switch
        {
            MapTypes.FreeGame or MapTypes.Campaign or MapTypes.Tutorial or MapTypes.UserMap or MapTypes.FreeGameAlias
                or MapTypes.TutorialAlias or MapTypes.UserMapAlias => ".s2m",
            10 => ".sav",
            MapTypes.CampaignA2m => ".a2m",
            MapTypes.Save => ".aav",
            _ => "",
        };
        string path = folder + name + extension;
        int dot = path.LastIndexOf('.');
        return (dot < 0 ? path : path[..dot]) + ".lua";
    }

    /// <summary>
    /// The vocabulary (lua.md §2.2): the property scripts run again with the <c>properties</c> table in replay mode, so the
    /// globals map scripts pass (<c>woodCutter</c>, <c>SizeLarge</c>, <c>sacrifice_olympicFlame</c>) and the helper functions
    /// exist with the data stage's values. [TODO] (lua.md §2.2, the remake's own): the mods' own data files are not replayed;
    /// create calls of the recording left over after core.game's scripts (another mod's records) are reported, not refused.
    /// </summary>
    void ReplayVocabulary(LuaState lua, MapScriptSource script)
    {
        var replay = new VocabularyReplay(script.Support.Vocabulary);
        replay.Install(lua);
        var host = new LuaPropertyScriptHost(lua);
        var scratch = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(scratch, "replay");
        PropertyScripts.Run(script.Files, new ModLog("core.game", line => script.Log?.Invoke($"vocabulary: {line}")),
            new PropertyDatabase(scratch, "replay"), host);
        // the map script's chunks run in the globals themselves, not in the data stage's naming proxy
        lua.ChunkEnvironment = null;
        if (!replay.IsComplete)
            ReportOnce("vocabulary", $"vocabulary replay: {script.Support.Vocabulary.Count - replay.Replayed} create calls of the data stage " +
                                     "were not replayed (the mods' own data files are not replayed yet)");
    }

    /// <summary>
    /// <c>Default.CallScript(path)</c> (<c>LuaDefault_CallScript</c> S 005cdfb0): the file found by its bare name
    /// (<c>FileScan::ResolvePath</c> S 006ef8a0, lua-runtime.md §3.2) runs in the same state; its error ends that file only.
    /// A request that finds no file runs an empty chunk.
    /// </summary>
    internal void CallScript(string request)
    {
        if (Lua is null || source is null || files is null) return;
        var path = files.Resolve(request);
        if (path is null)
        {
            ReportOnce("callscript:" + request, $"Default.CallScript: no file for {request}; it runs as an empty chunk");
            return;
        }
        var package = source.PackageFiles.FirstOrDefault(f => f.Name == path);
        if (package is not null)
        {
            Lua.RunChunk(package.Code, package.Name);
            return;
        }
        if (source.Files.Find(path) is { } entry) Lua.RunChunk(source.Files.ReadAllBytes(entry), entry.Path);
    }

    void OnLuaLog(string line)
    {
        source?.Log?.Invoke(line);
        if (line.StartsWith("Lua error in ", StringComparison.Ordinal) || line.StartsWith("Lua internal error", StringComparison.Ordinal))
            ReportOnce("error:" + line, line);
    }
}
