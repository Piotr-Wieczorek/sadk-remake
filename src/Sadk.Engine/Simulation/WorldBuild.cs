using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// The phases of building a world from a map, after the set-up (<see cref="SimSystem.Start"/>), in the original's order
/// (<c>nGame::System::BuildWorld</c> S 00784d40 → <c>Game_LoadWorldFromDescriptor</c> S 005ac770; docs/remake/sim-boundary.md
/// §5.2). Each phase calls <see cref="SimSystem.Build"/> on every system, in tick order unless a system moves itself within
/// a phase (<see cref="BuildOrderAttribute"/>). A world without a map has no phases.
/// <para>
/// Between <see cref="InitAfterMapLoad"/> and <see cref="Started"/> the world emits <see cref="WorldBuildEnd"/> and closes
/// the map-update batch it opened before <see cref="LoadMap"/> (its flush removes the doodads under the start buildings and
/// recomputes the construction flags of the changed cells).
/// </para>
/// </summary>
[ModApi]
public enum WorldBuildPhase
{
    /// <summary>
    /// The map's world part, in the file's order (save-format.md §3.2): map info and grids, resources (deposits, animals),
    /// doodads, ambients, navy, spawn points. The logic record before them (unique id counter, tick counter, timing) is the
    /// world's own (<see cref="World"/>). Nothing derived is computed; nothing is announced yet.
    /// </summary>
    LoadMap,

    /// <summary>
    /// The map script's top-level chunk (lua-runtime.md §4.2), before any player exists. The shipped free-game maps have
    /// no script.
    /// </summary>
    MapScript,

    /// <summary>
    /// <c>NLogic::System::PostLoad</c> S 005273d0 (save-format.md §3.6): object layers re-registered, derived lists rebuilt and
    /// the "added" events of every loaded object, in the original's order: village, street net, navy (routes, harbours),
    /// settlers, transport, resources (deposits with growth ≥ 0, animals), computer players, map info, doodads (static,
    /// temporary, blocking, each by ascending id), military, map, ambients, sacrifices, chests, spawn points.
    /// </summary>
    PostLoad,

    /// <summary>
    /// A new game only (map types 0, 1, 2, 100, 0x66; <see cref="MatchSetup.IsNewGameType"/>): the players from the setup with
    /// their start buildings (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60, players-victory.md §3.4), then the chests of
    /// a network match.
    /// </summary>
    NewGame,

    /// <summary>
    /// <c>MapModifier_InitAfterMapLoad</c> S 00673000: the construction flags of the whole map, the territory and exploration
    /// notifications.
    /// </summary>
    InitAfterMapLoad,

    /// <summary>
    /// After the batch closed, for a new game and for type 0x65: the win condition and map type stored, then the map script's
    /// <c>onStarted()</c>.
    /// </summary>
    Started,

    /// <summary>
    /// Always last: the map script's <c>onLoaded()</c>. Both script calls run with the tick counter still at −1.
    /// </summary>
    Loaded,
}

/// <summary>
/// Moves a system within one build phase, relative to another system, where the original's order of that phase differs
/// from its tick order (<see cref="WorldBuildPhase.PostLoad"/>: the navy before the settlers, the chests before the spawn
/// points). The moves are applied to the tick order one after the other, in tick order of the moving systems; naming a
/// system no loaded mod declares is an error of the catalog.
/// </summary>
[ModApi]
[AttributeUsage(AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public sealed class BuildOrderAttribute : Attribute
{
    public BuildOrderAttribute(WorldBuildPhase phase) => Phase = phase;

    public WorldBuildPhase Phase { get; }

    /// <summary>
    /// The system this one runs right after in the phase.
    /// </summary>
    public string? After { get; set; }

    /// <summary>
    /// The system this one runs right before in the phase.
    /// </summary>
    public string? Before { get; set; }
}

/// <summary>
/// What a world's build hands its systems: the world, its setup and registry, the map (null in no phase that runs: a
/// world without a map has no phases), whether it is a new game, and the build's report.
/// </summary>
[ModApi]
public sealed class WorldBuild
{
    internal WorldBuild(World world, S2mMap map, bool newGame, MapScriptSource? script)
    {
        World = world;
        Map = map;
        IsNewGame = newGame;
        Script = script;
    }

    public World World { get; }
    public MatchSetup Setup => World.Setup;

    /// <summary>
    /// The registry the world reads its types from.
    /// </summary>
    public Registry.Registry Registry => World.Registry ?? throw new InvalidOperationException("a world from a map needs a registry");

    /// <summary>
    /// The map's world part as the file stores it. Systems copy what they keep: the map object belongs to the caller.
    /// </summary>
    public S2mMap Map { get; }

    /// <summary>
    /// A section of the map for the system that owns it (<see cref="IMapSectionSource"/>), in any phase; null when the map has none
    /// or its form is newer than the owner reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public MapSection? Section(string id) => World.ReadableSection(Map, id);

    /// <summary>
    /// The map's script (<see cref="WorldInputs.Script"/>), null for none: the map-script system runs it from the
    /// <see cref="WorldBuildPhase.MapScript"/> phase on.
    /// </summary>
    public MapScriptSource? Script { get; }

    /// <summary>
    /// The map type is one of a new game (<see cref="MatchSetup.IsNewGameType"/>): players are created from the setup.
    /// </summary>
    public bool IsNewGame { get; }

    /// <summary>
    /// Notes a problem of the map that the build worked around as the original does (an id stored twice, a type the
    /// registry lacks); <see cref="World.BuildWarnings"/> keeps them in order.
    /// </summary>
    public void Warn(string message) => World.AddBuildWarning(message);
}

/// <summary>
/// What a world is built from besides the mod set's code and the setup: the registry its types come from, the map's
/// world part (null for a world without a map) and the map's script (null for a map without one, or a runner that does not
/// run scripts). The map and its script are simulation input (docs/remake/mods.md §8.3): every machine and every replay must
/// build from the same bytes, which the setup's <see cref="MatchSetup.Map"/> names with their hash.
/// </summary>
public sealed record WorldInputs(Registry.Registry? Registry = null, S2mMap? Map = null, MapScriptSource? Script = null)
{
    /// <summary>
    /// A save to load: <see cref="Map"/> is then its map part, and the build reads its logic part (<see cref="World.Load(SimulationCatalog, Registry.Registry, SaveGame, MapScriptSource)"/>).
    /// </summary>
    public SaveGame? Save { get; init; }

    /// <summary>
    /// The match settings a replay starts with (<see cref="Simulation.MatchSettings"/>, the log's record; empty for a log of
    /// before match settings: the declared defaults); null for a new match, which takes the settings' current values. A
    /// <see cref="Save"/> brings its own.
    /// </summary>
    public IReadOnlyList<(string Name, string Value)>? MatchSettings { get; init; }
}

/// <summary>
/// The logic system's timing values a world starts with (<c>NLogic::System</c> +0x74, +0x78, +0x7c; logic-core.md §3.1):
/// zero for a world without a map (<c>InitSubsystems</c> S 00527f70), else the map's stored values with the load rule of
/// <c>NLogic::System::Load</c> S 00527d60 (when <c>nextTickTime ≤ accumulatedTime</c>, <c>accumulatedTime = nextTickTime −
/// 0.01</c>), so a shipped map (0, 0, 0) starts 0.01 s before its first tick is due. The tick driver starts its clock from it.
/// </summary>
public readonly record struct LogicClock(float FrameDelta, float NextTickTime, float AccumulatedTime);
