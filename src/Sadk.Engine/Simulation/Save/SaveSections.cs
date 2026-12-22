using Sadk.Formats.Map;

namespace Sadk.Engine.Simulation;

/// <summary>
/// Where a system's save section goes (save-format.md §2.5).
/// </summary>
[ModApi(Since = "0.3")]
public enum SavePart
{
    /// <summary>
    /// The original's logic part (<c>GameFile_SaveLogic</c> S 005a9ec0), after the tag <c>Game File Logic</c> v6 and the
    /// random generator, in the order of the sections' <see cref="SaveSectionAttribute.After"/> chain: players, village,
    /// settlers, transport, military, street net, computer players, statistics, script, quests, sacrifices, chests. Only the
    /// original's sections belong here: a section a mod set lacks would shift every byte after it.
    /// </summary>
    Logic,

    /// <summary>
    /// The remake's extension part after the logic part (the original stops reading after its chests and never looks at the
    /// rest): each section under its system's id with its length, so a save can be read by a mod set that lacks the system
    /// (its section is skipped with a warning) and a system's state the original does not save can be kept.
    /// </summary>
    Extension,
}

/// <summary>
/// Declares where a system that implements <see cref="ISaveSection"/> writes (<see cref="SavePart"/>) and its place among the
/// other sections of the part: <c>After</c> and <c>Before</c> name the ids of the systems whose sections come right before and
/// after it, as <see cref="SimSystemAttribute"/> does for the tick; sections that the constraints leave in the same place keep
/// the tick order. A system without the attribute writes into <see cref="SavePart.Extension"/>.
/// </summary>
[AttributeUsage(AttributeTargets.Class, Inherited = false)]
[ModApi(Since = "0.3")]
public sealed class SaveSectionAttribute : Attribute
{
    public SaveSectionAttribute(SavePart part) => Part = part;
    public SavePart Part { get; }
    public string? After { get; set; }
    public string? Before { get; set; }
}

/// <summary>
/// A system's part of a save (save-format.md §2.1: the original's <c>Store</c>, <c>Load</c> and <c>PostLoad</c> slots). The
/// world writes the sections in the order of <see cref="SaveSectionAttribute"/> and reads them back in the same order into a
/// world built from the save's map part (<see cref="World.Save(Stream, LogicClock, IMessageArchive)"/>, <see cref="SaveGame"/>).
/// <para>
/// The contract, binding for every implementation:
/// </para>
/// <list type="bullet">
/// <item><description><see cref="Save"/> writes the section tag first and then the fields in the original's order where the
/// documents give it (the record layouts in §7 of each subsystem document, the versions of save-format.md Appendix A). It
/// changes nothing: the save is a pure reader of the state, between two ticks.</description></item>
/// <item><description><see cref="Load"/> reads the same fields back into the system as <see cref="SimSystem.Start"/> and the map
/// part's build phase left it, clearing first. It creates the objects with their stored ids (never a new id: the unique id
/// counter is already restored, and the load checks that it did not move), draws no random number, emits no event, and fills
/// the system's lookups by id, so that other systems can resolve references into it.</description></item>
/// <item><description><see cref="Relink"/> runs after every section was read, in the save order: references by id into other
/// systems' objects become object references (the original's <c>Reference::Relink</c>, save-format.md §2.1). Nothing else
/// changes.</description></item>
/// <item><description><see cref="PostLoad"/> runs in the build's post-load phase (<see cref="WorldBuildPhase.PostLoad"/>, the
/// original's <c>NLogic::System::PostLoad</c> order S 005273d0) right before the system's own <see cref="SimSystem.Build"/> of
/// that phase: it re-registers the objects with the map's layers and the indexes that are not saved (the original rebuilds
/// them, save-format.md §7) and announces every object with <see cref="EntityAdded"/> (<see cref="AddReason.Loaded"/>), in the
/// original's order, so the presentation builds its mirror of a loaded game as of a new one.</description></item>
/// </list>
/// What the original does not save is rebuilt the way the original rebuilds it, not saved; a system that keeps state the
/// original neither saves nor rebuilds (state of the remake's own) writes it into <see cref="SavePart.Extension"/>.
/// </summary>
[ModApi]
public interface ISaveSection
{
    void Save(SaveWriter w);

    void Load(SaveReader r, SaveLoad load);

    void Relink(SaveLoad load) { }

    void PostLoad(SaveLoad load) { }

    /// <summary>
    /// Right after the system's own <see cref="SimSystem.Build"/> of the post-load phase: where the original's post-load changes
    /// state that the save holds exactly (a clamp, a reset), a section of the remake's own may put the saved value back, so a
    /// loaded game continues as the uninterrupted one. Say so as a deviation wherever it is used.
    /// </summary>
    void AfterPostLoad(SaveLoad load) { }
}

/// <summary>
/// A system that holds part of the map part's state (save-format.md §3.2: map info, grids, resources, doodads, ambients, navy,
/// spawn points): on a save it copies its live state into the map record that is then written in the map file's own layout
/// (<c>S2mWriter</c>), and on a load the world's build reads it back through the ordinary <see cref="WorldBuildPhase.LoadMap"/>
/// phase, as the original's <c>GameFile_LoadMap</c> reads a save's map part with the map loader. Systems are asked in tick
/// order; the record starts empty, with the logic system's record (id counter, timing, tick) already set by the world. Each
/// source names the map part's sections it writes (<see cref="MapSections"/>); a section no system of the mod set writes is
/// the one the world was built with, copied by the world (<see cref="MapPartSections"/>).
/// </summary>
public interface IMapPartSource
{
    /// <summary>
    /// The sections of the map part this system writes in <see cref="ExportMap"/>, by their names in
    /// <see cref="MapPartSections"/>.
    /// </summary>
    IReadOnlyList<string> MapSections { get; }

    void ExportMap(S2mMap map);
}

/// <summary>
/// The sections of the map part after the logic system's record, named by their tags in the map file (<c>GameFile_SaveMap</c>
/// S 005a9fa0, the order of <c>S2mWriter</c>; save-format.md §3.2), each with the fields of the map record (<c>S2mMap</c>) it
/// holds. A section that no <see cref="IMapPartSource"/> of the mod set claims is copied from the map the world was built
/// with (a mod set without ships keeps the map's sea routes and harbours, which do not change without them).
/// </summary>
public static class MapPartSections
{
    /// <summary>
    /// <c>MapInfo</c>: the map's name, players, start positions, chests, initial goods and sacrifices.
    /// </summary>
    public const string Info = "MapInfo";

    /// <summary>
    /// <c>MapSystem</c>: the size, the elevation, patterns, grid states, ground resources, territory, exploration and continents.
    /// </summary>
    public const string Map = "MapSystem";

    /// <summary>
    /// <c>resources</c>: the deposits, the animals, the map's tree type and the animals' roam scheduling.
    /// </summary>
    public const string Resources = "resources";

    /// <summary>
    /// <c>DoodadsSystem</c>: the doodads of the three lists.
    /// </summary>
    public const string Doodads = "DoodadsSystem";

    /// <summary>
    /// <c>Logic Ambients</c>: the ambient sound sources.
    /// </summary>
    public const string Ambients = "Logic Ambients";

    /// <summary>
    /// <c>Navy System</c>: the sea routes and the harbours.
    /// </summary>
    public const string Navy = "Navy System";

    /// <summary>
    /// <c>Logic SpawnSystem</c>: the spawn points.
    /// </summary>
    public const string Spawns = "Logic SpawnSystem";

    /// <summary>
    /// The sections in the map part's order, each with how it is copied from one record into another.
    /// </summary>
    public static IReadOnlyList<(string Name, Action<S2mMap, S2mMap> Copy)> All { get; } = new (string, Action<S2mMap, S2mMap>)[]
    {
        (Info, (from, to) => to.Info = from.Info),
        (Map, (from, to) =>
        {
            to.Width = from.Width;
            to.Height = from.Height;
            to.MinHeight = from.MinHeight;
            to.VertexWidth = from.VertexWidth;
            to.VertexHeight = from.VertexHeight;
            to.Heights = from.Heights;
            to.Patterns = from.Patterns;
            to.GridStates = from.GridStates;
            to.GroundResources = from.GroundResources;
            to.Territory = from.Territory;
            to.Exploration = from.Exploration;
            to.Continent = from.Continent;
            to.Continents.AddRange(from.Continents);
            to.LandCellCount = from.LandCellCount;
        }),
        (Resources, (from, to) =>
        {
            to.ResourcesVersion = from.ResourcesVersion;
            to.Deposits.AddRange(from.Deposits);
            to.Animals.AddRange(from.Animals);
            to.MapTreeType = from.MapTreeType;
            to.RoamTurn = from.RoamTurn;
            to.RoamSearchesThisTick = from.RoamSearchesThisTick;
        }),
        (Doodads, (from, to) =>
        {
            for (int i = 0; i < to.Doodads.Length && i < from.Doodads.Length; i++) to.Doodads[i].AddRange(from.Doodads[i]);
        }),
        (Ambients, (from, to) => to.Ambients.AddRange(from.Ambients)),
        (Navy, (from, to) =>
        {
            to.Routes.AddRange(from.Routes);
            to.Harbors.AddRange(from.Harbors);
        }),
        (Spawns, (from, to) => to.Spawns.AddRange(from.Spawns)),
    };
}

/// <summary>
/// What a loading section is handed: the world being built, its build (the registry, warnings) and the save's versions.
/// </summary>
[ModApi]
public sealed class SaveLoad
{
    internal SaveLoad(World world, WorldBuild build, SaveGame save)
    {
        World = world;
        Build = build;
        Save = save;
    }

    public World World { get; }
    public WorldBuild Build { get; }
    public SaveGame Save { get; }
    public Registry.Registry Registry => Build.Registry;

    /// <summary>
    /// The version of the <c>Game File Logic</c> tag (6 for every save of this build and the original's last patch).
    /// </summary>
    public int LogicVersion => Save.LogicVersion;

    // the former sections an upgrade took
    internal HashSet<string> FormerRead { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// For an <see cref="ISaveUpgrade"/>: the section a system of an older version of the mod saved under
    /// <paramref name="systemId"/>, from its start; null when the save has none. It is also given for a system that still
    /// saves, for the members it no longer has. A section nobody reads is dropped, and the player is told of it
    /// (<see cref="World.DroppedMods"/>).
    /// </summary>
    public SaveReader? Former(string systemId)
    {
        if (Save.Extension(systemId, Registry) is not { } section) return null;
        FormerRead.Add(systemId);
        return section;
    }

    /// <summary>
    /// Notes something the load worked around (<see cref="World.BuildWarnings"/>).
    /// </summary>
    public void Warn(string message) => Build.Warn(message);
}
