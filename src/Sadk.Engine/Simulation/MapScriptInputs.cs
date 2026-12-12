using Sadk.Engine.Assets;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;
using Sadk.Engine.Mods;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A script file of a map package or of the game's data: its chunk name (the logical path) and its converted bytes, one byte
/// per character (docs/remake/lua.md §3.2).
/// </summary>
public sealed record MapScriptFile(string Name, byte[] Code);

/// <summary>
/// What a mod set gives every match state (docs/remake/lua.md §2.2): the libraries registered for <see cref="LuaContext.Match"/>
/// in load order, and the data stage's create calls in their order, which the vocabulary replay checks against.
/// </summary>
public sealed record MatchScriptSupport(LuaLibraries Libraries, IReadOnlyList<CreateCall> Vocabulary)
{
    /// <summary>
    /// The compiler of the maps' C# scripts (docs/remake/map-editor.md §6.2), against the simulation code of every mod of the
    /// set; null where a host runs none.
    /// </summary>
    public MapScriptBuild? Code { get; init; }
}

/// <summary>
/// What a map's C# script is to the engine, which compiles and loads it: core.game's base class <c>MapScript</c> implements it, and a
/// map's script has exactly one class that does (<see cref="MapScriptBuild"/>).
/// </summary>
public interface IMapScript
{
}

/// <summary>
/// The map script a world runs (lua-runtime.md §4.2; docs/remake/lua.md §4.1): the package's <c>script/&lt;name&gt;.lua</c>, the
/// game's file system its <c>Default.CallScript</c> requests and the vocabulary replay read from (the original's bare-name
/// resolution over every file, lua-runtime.md §3.2), and the mod set's match libraries and create recording. Like the map
/// it is simulation input: every machine and every replay must run the same bytes.
/// <para>
/// A map whose script is C# has it compiled in <see cref="Code"/> and no Lua script here. The source's maker disposes it when the
/// match is over, which unloads the script's assembly.
/// </para>
/// </summary>
/// <param name="Script">The Lua map script; null for a C# script.</param>
/// <param name="Files">The game's file system (the converted installation and the mods' layers).</param>
/// <param name="Support">The mod set's match libraries and create recording.</param>
public sealed record MapScriptSource(MapScriptFile? Script, VirtualFileSystem Files, MatchScriptSupport Support) : IDisposable
{
    /// <summary>
    /// The map's C# script, compiled and loaded; null for a Lua script.
    /// </summary>
    public MapScriptCode? Code { get; init; }

    /// <summary>
    /// Unloads the C# script's assembly (<see cref="MapScriptCode.Dispose"/>); the world it ran in must be out of use.
    /// </summary>
    public void Dispose() => Code?.Dispose();

    /// <summary>
    /// The package's other script files (the cutscene paths, <c>script/&lt;name&gt;_&lt;n&gt;&lt;cutscene&gt;.lua</c>): a
    /// <c>Default.CallScript</c> request finds them by bare name as it finds the game's files.
    /// </summary>
    public IReadOnlyList<MapScriptFile> PackageFiles { get; init; } = Array.Empty<MapScriptFile>();

    /// <summary>
    /// Where the script host writes its lines (errors, the calls it does not provide yet); the original discards them
    /// (lua-runtime.md §3.4). Null: nowhere.
    /// </summary>
    public Action<string>? Log { get; init; }
}
