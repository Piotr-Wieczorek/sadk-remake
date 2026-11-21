using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Formats.Lobby;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Sadk.Presentation.Lobby;

/// <summary>
/// An object of the lobby world as the view placed it, drawn or not: its scene entry, its class and where it stands in
/// Godot's axes (<see cref="LobbyAxes.Placement"/>). The later phases (picking, doors) read these.
/// </summary>
public sealed record LobbyPlacedObject(LobbySceneObject Source, LobbyObjectClass Class, Vector3 Position, Quaternion Rotation, bool Drawn);

/// <summary>
/// The 3D village behind the main menu, built from <see cref="LobbyData"/> (lobby-world-client.md §3.1, §3.11): one node per
/// zone with only the shown zone visible (<see cref="ShowZone"/>), under it one node per render-mask category
/// (<see cref="SetCategories"/> turns the minor buildings and vegetation off for the option "object details"), and in
/// them the objects: a <c>MeshInstance3D</c> per object and mesh of the class's model, or, for a class with
/// <c>instancing="true"</c>, <c>MultiMeshInstance3D</c>s of the class's objects, one per mesh and cell of
/// <see cref="CellSize"/> units. A class's <c>fadeout_start</c> and <c>fadeout_end</c> are Godot's visibility range with
/// fade. A class that is not <c>visible</c> is not drawn; the avatar, board and other non-mesh classes are not built yet.
/// A zone's objects are built when the zone is first shown.
/// <para>
/// Materials come from <see cref="LobbyMaterialProviders.Current"/> (<see cref="ILobbyMaterials"/>), one per surface of a mesh,
/// set on the mesh itself. The zone's fog, ambient light and sun are the view's <see cref="LobbyZoneEnvironment"/>. Meshes of
/// the <c>skydome</c> gfx class are placed like any object (at the origin; they do not follow the camera, S 005186a0) and
/// their default material is unfogged.
/// </para>
/// <para>
/// A fade by Godot's visibility range acts on a whole node: a <c>MultiMesh</c> cell fades as one, from the cell's centre.
/// The original fades each object (a per-instance opacity in its shader); a material that does it reads
/// <see cref="LobbyMaterialRequest.Instanced"/>. [TODO] S 00518b70: per-object fade of instanced classes.
/// </para>
/// </summary>
public sealed partial class LobbyWorldView : Node3D
{
    /// <summary>
    /// The side of a cell of an instanced class's <c>MultiMesh</c>, in world units (the remake's own: small enough that a
    /// cell's distance stands for its objects', large enough for few draw calls).
    /// </summary>
    public const float CellSize = 16f;

    readonly Dictionary<int, Node3D> zones = new();
    readonly Dictionary<(int Zone, LobbyRenderCategory Category), Node3D> categories = new();
    readonly Dictionary<string, ModelAsset?> models = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<(string File, string? Mesh), MeshPart[]> loadedParts = new();
    readonly Dictionary<LobbyObjectClass, MeshPart[]> parts = new(ReferenceEqualityComparer.Instance);
    readonly HashSet<ArrayMesh> prepared = new();
    readonly List<LobbyPlacedObject> placed = new();
    readonly HashSet<string> reported = new(StringComparer.OrdinalIgnoreCase);
    readonly HashSet<int> built = new();
    readonly LobbyRenderCategory[] categoryOrder = Enum.GetValues<LobbyRenderCategory>()
        .Where(c => c != LobbyRenderCategory.None && c != LobbyRenderCategory.All).ToArray();

    readonly RenderContext rc = null!;
    readonly LobbyRanks ranks = null!;
    ILobbyMaterials materials = null!;
    LobbyRenderCategory visibleCategories = LobbyRenderCategory.All;
    Dictionary<string, VfsEntry>? modelsByName;

    /// <summary>
    /// The material a KEX material that lists no texture falls back to (lobby-rendering.md §3.1).
    /// </summary>
    const string FallbackMaterial = "default_opacity";

    static readonly StandardMaterial3D NotDrawn = new()
    {
        ResourceName = "not drawn", Transparency = BaseMaterial3D.TransparencyEnum.AlphaScissor,
        AlbedoColor = new Color(1, 1, 1, 0), AlphaScissorThreshold = 0.5f, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
    };

    sealed record MeshPart(SadkMesh Data, ArrayMesh Mesh);

    /// <summary>
    /// What was loaded (the world, its object classes and materials).
    /// </summary>
    public LobbyData Data { get; } = null!;

    /// <summary>
    /// The zone's light, fog and background.
    /// </summary>
    public LobbyZoneEnvironment ZoneEnvironment { get; } = null!;

    /// <summary>
    /// The zone shown (0 outdoors; the menu shows 0).
    /// </summary>
    public int Zone { get; private set; } = -1;

    /// <summary>
    /// Every object of the scene files, in file order, with its class and place; drawn or not. Objects whose class
    /// <c>lobbyobj.xml</c> does not have are left out (<see cref="Problems"/>).
    /// </summary>
    public IReadOnlyList<LobbyPlacedObject> Placed => placed;

    /// <summary>
    /// What went wrong while building (a class that does not exist, a model or texture that is missing), each once.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The number of nodes the shown zone's objects made: <c>MeshInstance3D</c>s and <c>MultiMeshInstance3D</c>s.
    /// </summary>
    public int NodeCount { get; private set; }

    /// <summary>
    /// For Godot, which makes a node type's objects itself in some cases.
    /// </summary>
    public LobbyWorldView() { }

    /// <param name="rc">The file system, asset cache and texture cache (the loaded mods' view of the data)</param>
    /// <param name="data">The world's data (<see cref="LobbyData.Load"/> with <see cref="RenderContext.Document"/> as the lookup)</param>
    /// <param name="materials">The materials; null takes <see cref="LobbyMaterialProviders.Current"/></param>
    public LobbyWorldView(RenderContext rc, LobbyData data, ILobbyMaterials? materials = null)
    {
        Name = "LobbyWorld";
        this.rc = rc;
        Data = data;
        this.materials = materials ?? LobbyMaterialProviders.Current;
        ranks = new LobbyRanks(data.ObjectClasses.All);
        ZoneEnvironment = new LobbyZoneEnvironment();
        AddChild(ZoneEnvironment);
        foreach (var o in data.Objects)
        {
            if (data.ObjectClasses.Find(o.Class) is not { } cls)
            {
                Problem($"object {o.Name}: class {o.Class} is not in lobbyobj.xml");
                continue;
            }
            var (pos, rot) = LobbyAxes.Placement(o);
            placed.Add(new LobbyPlacedObject(o, cls, new Vector3(pos.X, pos.Y, pos.Z), new Quaternion(rot.X, rot.Y, rot.Z, rot.W),
                LobbyObjectRules.IsDrawn(cls) && LobbyObjectRules.Model(cls) is not null));
        }
    }

    /// <summary>
    /// Loads the world by name through the render context's documents (<c>lobby/scene/world1.xml</c> and what it names).
    /// </summary>
    public static LobbyWorldView Load(RenderContext rc, string worldName = LobbyWorldFile.DefaultWorldName, ILobbyMaterials? materials = null) =>
        new(rc, LobbyData.Load(rc.Document, worldName), materials);

    /// <summary>
    /// Shows <paramref name="zone"/> only, building its objects on first use, and applies its light, fog and background.
    /// </summary>
    public void ShowZone(int zone)
    {
        if (built.Add(zone)) BuildZone(zone);
        Zone = zone;
        foreach (var (z, node) in zones) node.Visible = z == zone;
        var settings = zone is >= 0 and < LobbyZoneSettings.MaxZones ? Data.Zones[zone] : null;
        ZoneEnvironment.Apply(settings);
        materials.ZoneShown(new LobbyZoneContext(zone, settings, rc));
        NodeCount = zones.TryGetValue(zone, out var n) ? CountNodes(n) : 0;
    }

    /// <summary>
    /// Draws the categories in <paramref name="mask"/> only (the render mask; <see cref="LobbyObjectRules.CategoriesAtDetails"/>
    /// gives the one the option "object details" sets).
    /// </summary>
    public void SetCategories(LobbyRenderCategory mask)
    {
        visibleCategories = mask;
        foreach (var ((_, category), node) in categories) node.Visible = (mask & category) != 0;
    }

    public override void _Process(double delta)
    {
        if (GetViewport()?.GetCamera3D() is { } camera) materials.Frame(camera, delta);
    }

    void BuildZone(int zone)
    {
        var node = new Node3D { Name = $"Zone{zone}", Visible = false };
        zones[zone] = node;
        AddChild(node);
        // one MeshInstance3D per drawn object and mesh; an instanced class is gathered into cells first
        var instanced = new Dictionary<LobbyObjectClass, List<LobbyPlacedObject>>();
        foreach (var o in placed)
        {
            if (!o.Drawn || o.Source.Zone != zone) continue;
            if (o.Class.Instancing)
            {
                if (!instanced.TryGetValue(o.Class, out var list)) instanced[o.Class] = list = new();
                list.Add(o);
                continue;
            }
            foreach (var part in Parts(o.Class)) AddInstance(zone, o, part);
        }
        foreach (var (cls, objects) in instanced) AddCells(zone, cls, objects);
    }

    Node3D CategoryNode(int zone, LobbyObjectClass cls)
    {
        var category = LobbyObjectRules.Category(cls);
        if (categories.TryGetValue((zone, category), out var n)) return n;
        n = new Node3D { Name = category.ToString(), Visible = (visibleCategories & category) != 0 };
        zones[zone].AddChild(n);
        categories[(zone, category)] = n;
        return n;
    }

    void AddInstance(int zone, LobbyPlacedObject o, MeshPart part)
    {
        var mi = new MeshInstance3D
        {
            Name = Safe(o.Source.Name),
            Mesh = part.Mesh,
            Transform = new Transform3D(new Basis(o.Rotation), o.Position),
            CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        };
        Fade(mi, o.Class);
        CategoryNode(zone, o.Class).AddChild(mi);
    }

    void AddCells(int zone, LobbyObjectClass cls, List<LobbyPlacedObject> objects)
    {
        var meshParts = Parts(cls);
        if (meshParts.Length == 0) return;
        foreach (var cell in objects.GroupBy(o => (X: (int)MathF.Floor(o.Position.X / CellSize), Z: (int)MathF.Floor(o.Position.Z / CellSize))))
        {
            var members = cell.ToList();
            var centre = members.Aggregate(Vector3.Zero, (a, o) => a + o.Position) / members.Count;
            foreach (var part in meshParts)
            {
                var mm = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, Mesh = part.Mesh, InstanceCount = members.Count };
                for (int i = 0; i < members.Count; i++)
                    mm.SetInstanceTransform(i, new Transform3D(new Basis(members[i].Rotation), members[i].Position - centre));
                var mmi = new MultiMeshInstance3D
                {
                    Name = Safe($"{cls.Name}_{cell.Key.X}_{cell.Key.Z}"),
                    Multimesh = mm,
                    Position = centre,
                    CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
                };
                Fade(mmi, cls);
                CategoryNode(zone, cls).AddChild(mmi);
            }
        }
    }

    static void Fade(GeometryInstance3D node, LobbyObjectClass cls)
    {
        if (LobbyObjectRules.Fade(cls) is not { } fade) return;
        var range = LobbyObjectRules.VisibilityRange(fade);
        node.VisibilityRangeBegin = range.Begin;
        node.VisibilityRangeEnd = range.End;
        node.VisibilityRangeEndMargin = range.Margin;
        if (range.Margin > 0) node.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
    }

    int CountNodes(Node n)
    {
        int count = n is MeshInstance3D or MultiMeshInstance3D ? 1 : 0;
        foreach (var c in n.GetChildren()) count += CountNodes(c);
        return count;
    }

    /// <summary>
    /// The meshes of the class's model it draws, with their surfaces' materials made for this class: the mesh the class
    /// names, or all the model's meshes that have a material and triangles. The materials are set on the mesh, and a request
    /// carries the class (its rank, fade, instancing), so a second class with the same model draws a copy of the mesh with
    /// materials of its own.
    /// </summary>
    MeshPart[] Parts(LobbyObjectClass cls)
    {
        if (parts.TryGetValue(cls, out var known)) return known;
        var list = new List<MeshPart>();
        foreach (var p in ModelParts(cls))
        {
            var part = prepared.Add(p.Mesh) ? p : p with { Mesh = (ArrayMesh)p.Mesh.Duplicate() };
            if (part != p) prepared.Add(part.Mesh);
            Prepare(cls, part);
            list.Add(part);
        }
        return parts[cls] = list.ToArray();
    }

    /// <summary>
    /// The meshes of the class's model as loaded, once per model and mesh name.
    /// </summary>
    MeshPart[] ModelParts(LobbyObjectClass cls)
    {
        if (LobbyObjectRules.Model(cls) is not { } model) return [];
        if (loadedParts.TryGetValue(model, out var known)) return known;
        var list = new List<MeshPart>();
        if (LoadModel(model.File) is { } asset)
        {
            var wanted = model.Mesh is null
                ? asset.Data.Meshes.Where(m => m.Primitives.Any(p => p.Material is not null && p.Indices.Length > 0))
                : asset.Data.Meshes.Where(m => m.Name.Equals(model.Mesh, StringComparison.OrdinalIgnoreCase));
            foreach (var m in wanted)
                if (asset.Meshes.TryGetValue(m.Name, out var mesh)) list.Add(new MeshPart(m, mesh));
            if (list.Count == 0) Problem($"{cls.Name}: mesh {model.Mesh ?? "(any)"} not in {model.File}");
        }
        return loadedParts[model] = list.ToArray();
    }

    /// <summary>
    /// Sets the material of every surface of the mesh for <paramref name="cls"/>.
    /// </summary>
    void Prepare(LobbyObjectClass cls, MeshPart part)
    {
        int surface = 0;
        foreach (var prim in part.Data.Primitives.Where(p => p.Indices.Length > 0))
        {
            var surfaceMaterial = prim.Material ?? new SadkMaterial();
            // a material without textures is never drawn; its surface gets one that discards every pixel
            // [TODO] S 00509db0: leave such a surface out of the mesh instead of drawing it to nothing
            if (surfaceMaterial.Textures.Count == 0)
            {
                part.Mesh.SurfaceSetMaterial(surface++, NotDrawn);
                continue;
            }
            // MaterialManager: the KEX material's lower-cased name must equal an entry of materials.xml, else default_opacity
            var definition = Data.Materials.Find(surfaceMaterial.Name.ToLowerInvariant()) ?? Data.Materials.Find(FallbackMaterial);
            var request = new LobbyMaterialRequest(cls, surfaceMaterial, definition, rc,
                cls.Instancing, LobbyObjectRules.Category(cls), ranks.Priority(cls.Rank));
            var material = materials.For(request);
            material.RenderPriority = request.RenderPriority;
            part.Mesh.SurfaceSetMaterial(surface++, material);
        }
        foreach (var line in rc.Log) Problem(line);
        rc.Log.Clear();
    }

    ModelAsset? LoadModel(string file)
    {
        if (models.TryGetValue(file, out var known)) return known;
        ModelAsset? model = null;
        if (FindModel(file) is not { } entry) Problem($"model {file} not found");
        else
        {
            try { model = rc.Assets.Load<object>(entry.Path, AssetKinds.Model) as ModelAsset; }
            catch (AssetLoadException e) { Problem($"{entry.Path}: {e.Message}"); }
        }
        return models[file] = model;
    }

    /// <summary>
    /// The model file a class names (<c>file</c>, a bare name with the original's extension: <c>Grass1.kex</c>): the original
    /// finds it by name below <c>data</c> (S 006ef8a0, <see cref="Sadk.Formats.Install.BareNameIndex"/>); the converted
    /// data has another extension, so the lookup is by bare name without it, among the lobby's models.
    /// </summary>
    VfsEntry? FindModel(string file)
    {
        modelsByName ??= rc.Vfs.Enumerate(AssetKinds.Model)
            .Where(e => e.Path.StartsWith(LobbyData.Folder + "/", StringComparison.OrdinalIgnoreCase))
            .GroupBy(e => LogicalPath.Key(LogicalPath.WithoutExtension(e.Path[(e.Path.LastIndexOf('/') + 1)..])))
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        var bare = file.Replace('\\', '/');
        bare = bare[(bare.LastIndexOf('/') + 1)..];
        return modelsByName.GetValueOrDefault(LogicalPath.Key(LogicalPath.WithoutExtension(bare))) ?? rc.Find(file, AssetKinds.Model);
    }

    void Problem(string line)
    {
        if (reported.Add(line)) Problems.Add(line);
    }

    static string Safe(string name) => string.IsNullOrEmpty(name) ? "_" : name.Replace(':', '_').Replace('/', '_').Replace('@', '_').Replace('.', '_').Replace('%', '_').Replace('"', '_');
}
