using System.Globalization;
using System.Xml.Linq;

namespace Sadk.Formats.Lobby;

/// <summary>
/// An object class of <c>config/lobbyobj.xml</c>: one <c>&lt;lobbyobj&gt;</c> (<c>LobbyObjConfig</c> S 004ffe70, S 00502e60,
/// S 00502a90; lobby-world-client.md §2.4).
/// </summary>
/// <param name="Name">The lower-cased <c>name</c>: the key scene objects refer to by their lower-cased <c>type</c></param>
/// <param name="GfxClass"><c>gfxclass</c> (lower-cased): <c>std</c>, <c>avatar</c>, <c>skydome</c> or a minigame board; an unknown one leaves the original without a graphics object</param>
/// <param name="ControllerClass"><c>controllerclass</c> (lower-cased): <c>customize</c>, <c>character</c>, <c>none</c>, anything else is the static controller</param>
/// <param name="GfxParameters"><c>gfxparm</c>'s attributes in file order, names as written, values as written</param>
public sealed record LobbyObjectClass(
    string Name, string GfxClass, string ControllerClass, IReadOnlyList<KeyValuePair<string, string>> GfxParameters)
{
    /// <summary>
    /// A <c>gfxparm</c> attribute by its exact name, or null.
    /// </summary>
    public string? Parameter(string name)
    {
        foreach (var p in GfxParameters)
            if (p.Key == name) return p.Value;
        return null;
    }

    /// <summary><c>file</c>: the model's file (<c>.kex</c> in the original, <c>.glb</c> once converted). [known] S 005191c0</summary>
    public string? File => Parameter("file");

    /// <summary><c>mesh</c>: the mesh inside the file. [known] S 005191c0</summary>
    public string? Mesh => Parameter("mesh");

    /// <summary>
    /// <c>collision_mesh</c>: a mesh name, <c>none</c> for no collision, null (absent) for the visual mesh. [known] S 005191c0
    /// </summary>
    public string? CollisionMesh => Parameter("collision_mesh");

    /// <summary><c>collision_mesh_move</c>: the mesh that only blocks walking. [known] S 005191c0</summary>
    public string? CollisionMeshMove => Parameter("collision_mesh_move");

    /// <summary><c>scene_trigger</c>: the door volume's mesh. [known] S 005191c0</summary>
    public string? SceneTrigger => Parameter("scene_trigger");

    /// <summary><c>transition_area</c>: the transition volume's mesh. [known] S 005191c0</summary>
    public string? TransitionArea => Parameter("transition_area");

    /// <summary><c>scene</c>: the zone a door leads to (null without the attribute). [known] S 005191c0</summary>
    public int? TargetScene => IntParameter("scene");

    /// <summary><c>node_hierarchy</c>: the animated node set. [known] S 005191c0</summary>
    public string? NodeHierarchy => Parameter("node_hierarchy");

    /// <summary><c>node_hierarchy_scale</c>, default 1. [known] S 005191c0</summary>
    public float NodeHierarchyScale => FloatParameter("node_hierarchy_scale") ?? 1f;

    /// <summary><c>lod_class</c> as written (lower-cased), null when absent: the renderer maps it to its mask (S 0051d410).</summary>
    public string? LodClass => Parameter("lod_class")?.ToLowerInvariant();

    /// <summary><c>fadeout_start</c>; null: no fade. [known] S 005191c0</summary>
    public float? FadeoutStart => FloatParameter("fadeout_start");

    /// <summary><c>fadeout_end</c>; null: no fade. [known] S 005191c0</summary>
    public float? FadeoutEnd => FloatParameter("fadeout_end");

    /// <summary><c>rank</c>: the fixed draw order key, default −1. [known] S 005191c0</summary>
    public int Rank => IntParameter("rank") ?? -1;

    /// <summary><c>instancing</c>: <c>true</c> loads the mesh for instanced drawing. [known] S 005191c0</summary>
    public bool Instancing => BoolParameter("instancing") ?? false;

    /// <summary><c>visible</c>: <c>false</c> hides the mesh; absent is visible. [known] S 005191c0</summary>
    public bool Visible => BoolParameter("visible") ?? true;

    /// <summary><c>selectionValue</c>: non-zero makes the object pickable. [known] S 005191c0</summary>
    public int SelectionValue => IntParameter("selectionValue") ?? 0;

    /// <summary><c>selectionDecalOffsetY</c>. [known] S 005191c0</summary>
    public float SelectionDecalOffsetY => FloatParameter("selectionDecalOffsetY") ?? 0f;

    /// <summary><c>selectionDecalSize</c>. [known] S 005191c0</summary>
    public float SelectionDecalSize => FloatParameter("selectionDecalSize") ?? 0f;

    int? IntParameter(string name) =>
        Parameter(name) is { } s && int.TryParse(s.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;

    float? FloatParameter(string name) =>
        Parameter(name) is { } s && LobbyXml.TryFloat(s, out var v) ? v : null;

    bool? BoolParameter(string name) => Parameter(name) is { } s ? s.Trim().Equals("true", StringComparison.OrdinalIgnoreCase) : null;
}

/// <summary>
/// The object classes of <c>lobbyobj.xml</c>, looked up by lower-cased name (<c>LobbyObjConfig::FindEntry</c> S 004ffe70).
/// </summary>
public sealed class LobbyObjectClasses
{
    readonly Dictionary<string, LobbyObjectClass> byName = new(StringComparer.Ordinal);

    /// <summary>
    /// The classes in file order.
    /// </summary>
    public IReadOnlyList<LobbyObjectClass> All { get; }

    LobbyObjectClasses(IReadOnlyList<LobbyObjectClass> all)
    {
        All = all;
        foreach (var c in all) byName.TryAdd(c.Name, c);
    }

    /// <summary>
    /// The class by name without regard to case, or null (the original crashes on a scene object of an unknown class,
    /// S 004f6ca0; the caller decides what to do).
    /// </summary>
    public LobbyObjectClass? Find(string name) => byName.GetValueOrDefault(name.ToLowerInvariant());

    /// <summary>
    /// Reads every <c>&lt;lobbyobj&gt;</c> of the file. The first of two equal names wins the lookup. [inferred]
    /// </summary>
    public static LobbyObjectClasses Read(XDocument document)
    {
        var list = new List<LobbyObjectClass>();
        foreach (var e in document.Root?.Elements("lobbyobj") ?? Enumerable.Empty<XElement>())
        {
            var parms = e.Element("gfxparm")?.Attributes().Select(a => new KeyValuePair<string, string>(a.Name.LocalName, a.Value)).ToList()
                ?? new List<KeyValuePair<string, string>>();
            list.Add(new LobbyObjectClass(
                (LobbyXml.Str(e, "name") ?? "").ToLowerInvariant(),
                (LobbyXml.Str(e, "gfxclass") ?? "").ToLowerInvariant(),
                (LobbyXml.Str(e, "controllerclass") ?? "").ToLowerInvariant(),
                parms));
        }
        return new LobbyObjectClasses(list);
    }
}
