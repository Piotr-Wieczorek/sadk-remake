using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Assets;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor.Objects;

/// <summary>
/// What a picture of the object list shows (<see cref="ObjectPictures.Model(PictureSubject)"/>): a landscape element of <c>map_objects.xml</c> (a
/// deposit, a doodad, a cave: their <c>GfxName</c>) or an animal of <c>animals.xml</c>.
/// </summary>
/// <param name="Animal">an animal (a character), else a landscape element</param>
/// <param name="Name">the element's or the animal's name</param>
[ModApi(Since = "0.4")]
public readonly record struct PictureSubject(bool Animal, string Name)
{
    public override string ToString() => (Animal ? "animal:" : "element:") + Name;
}

/// <summary>
/// A file a picture is drawn from: the reference as the renderer resolves it, of its kind, and the file it resolved to.
/// </summary>
public readonly record struct PictureSource(AssetKind Kind, string Reference, VfsEntry Entry);

/// <summary>
/// The object list's studio (docs/remake/map-editor.md §4.2, pictures): an offscreen viewport with a world of its own, in which the
/// game's renderer draws the entries' visuals as the map draws them: an element through the object layer's visuals and batches
/// (<see cref="ObjectVisuals"/>, <see cref="ObjectBatch"/>: its mesh, its shaders and the globals they read), an animal through
/// the character layer's (<see cref="CharacterLibrary"/>, <see cref="CharacterBatch"/>) standing in its first clip. The camera is
/// orthographic, so the shaders take the map's own light without its local zones and the overview's switches (no fog, nothing
/// hidden by the fog of war: <see cref="RenderLayers.OverviewMarker"/>), and looks down at the game's slant; each subject is fitted
/// into a cell of its own. One render of up to <see cref="Columns"/> × <see cref="Rows"/> subjects every second frame at most, read
/// back the frame after it (as <see cref="MapPicture"/> reads its picture back), so a long list costs a little each frame and never
/// a stall.
/// </summary>
internal sealed partial class PictureStudio : SubViewport
{
    /// <summary>
    /// The cells of one render.
    /// </summary>
    public const int Columns = 4, Rows = 4;

    // the view's slant, degrees down from level (the remake's own: close to the game camera's)
    const float Pitch = 35f;
    // how much of a cell a subject fills (the remake's own)
    const float Fill = 0.92f;
    // an animal turned to show its side, degrees (the remake's own)
    const float AnimalYaw = 60f;
    // the studio's height above the ground, far over any water plane the shaders clip at (sadk_water_level)
    const float Height = 5000f, Distance = 100f;

    readonly EditorContext c = null!;
    readonly int side;
    readonly Camera3D camera = null!;
    readonly Func<int, IReadOnlyList<PictureSubject>> take = null!;
    readonly Action<PictureSubject, Image?, IReadOnlyList<PictureSource>> done = null!;
    ObjectVisuals? visuals;
    readonly List<ObjectBatch> objectBatches = new();
    readonly List<CharacterBatch> characterBatches = new();
    readonly List<(PictureSubject Subject, int Cell, List<PictureSource> From)> drawing = new();
    bool drawn;
    int idle;

    /// <summary>
    /// The frames without anything to draw after which the studio lets its visuals go (their meshes are copies of the models'):
    /// built again for the next picture.
    /// </summary>
    public static int IdleFrames { get; set; } = 300;

    public PictureStudio() { }

    /// <param name="c">the editor</param>
    /// <param name="side">a cell's side in pixels</param>
    /// <param name="take">the next subjects to draw, at most as many as asked</param>
    /// <param name="done">a subject's picture (null when it cannot be drawn) and the files it was drawn from</param>
    public PictureStudio(EditorContext c, int side, Func<int, IReadOnlyList<PictureSubject>> take,
        Action<PictureSubject, Image?, IReadOnlyList<PictureSource>> done)
    {
        Name = "PictureStudio";
        this.c = c;
        this.side = side;
        this.take = take;
        this.done = done;
        World3D = new World3D();
        Size = new Vector2I(Columns * side, Rows * side);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        RenderTargetClearMode = ClearMode.Always;
        TransparentBg = true;
        Msaa3D = Msaa.Msaa4X;
        PositionalShadowAtlasSize = 0;
        camera = new Camera3D
        {
            Name = "Camera", Projection = Camera3D.ProjectionType.Orthogonal, KeepAspect = Camera3D.KeepAspectEnum.Height, Size = Rows,
            Near = 1, Far = Distance * 2, Current = true,
            CullMask = RenderLayers.Objects | RenderLayers.Characters | RenderLayers.MirrorSun | RenderLayers.OverviewMarker,
            Transform = new Transform3D(Basis.FromEuler(new Vector3(-Mathf.DegToRad(Pitch), 0, 0)), new Vector3(0, Height, 0)),
        };
        AddChild(camera);
        // the shaders light themselves from the globals (sadk_light_dir, sadk_map_light_color, sadk_map_ambient); Godot calls their
        // light function only under a light, which the studio's camera sees (its layer is in the cull mask)
        AddChild(new DirectionalLight3D { Name = "Light", Layers = RenderLayers.MirrorSun, ShadowEnabled = false });
    }

    public override void _Ready() => camera.Environment = Environment();

    public override void _ExitTree()
    {
        FreeBatches();
        visuals?.Free();
        visuals = null;
    }

    public override void _Process(double delta)
    {
        if (drawn)
        {
            drawn = false;
            Read();
            return;
        }
        var subjects = take(Columns * Rows);
        if (subjects.Count == 0)
        {
            if (visuals is not null && ++idle >= IdleFrames)
            {
                visuals.Free();
                visuals = null;
            }
            return;
        }
        idle = 0;
        foreach (var s in subjects)
        {
            int cell = drawing.Count;
            var from = new List<PictureSource>();
            if (cell < Columns * Rows && Place(s, cell, from)) drawing.Add((s, cell, from));
            else done(s, null, from);
        }
        if (drawing.Count == 0) return;
        RenderTargetUpdateMode = UpdateMode.Once;
        drawn = true;
    }

    // the render read back, cut into its cells
    void Read()
    {
        var image = GetTexture().GetImage();
        if (image is not null)
        {
            if (image.IsCompressed()) image.Decompress();
            if (image.GetFormat() != Image.Format.Rgba8) image.Convert(Image.Format.Rgba8);
        }
        foreach (var (subject, cell, from) in drawing)
            done(subject, image?.GetRegion(new Rect2I(cell % Columns * side, cell / Columns * side, side, side)), from);
        drawing.Clear();
        FreeBatches();
    }

    void FreeBatches()
    {
        foreach (var b in objectBatches) b.Free();
        foreach (var b in characterBatches) b.Free();
        objectBatches.Clear();
        characterBatches.Clear();
    }

    // the map's environment without sky, fog and screen effects, the background clear (TransparentBg)
    Godot.Environment Environment()
    {
        var env = (Godot.Environment)c.Renderer.Environment.Environment.Duplicate();
        env.BackgroundMode = Godot.Environment.BGMode.ClearColor;
        env.FogEnabled = false;
        env.VolumetricFogEnabled = false;
        env.SsaoEnabled = false;
        env.SsilEnabled = false;
        env.SsrEnabled = false;
        env.SdfgiEnabled = false;
        env.GlowEnabled = false;
        return env;
    }

    // a subject in its cell; false when it has no visual
    bool Place(PictureSubject s, int cell, List<PictureSource> from)
    {
        var at = CellCentre(cell);
        long id = cell + 1;
        if (!s.Animal)
        {
            visuals ??= new ObjectVisuals(c.Render, c.Shown.Settings, ShaderMap.Of(c.Render), MapObjectVisuals.Of(c.Render),
                blendedFoliage: false, ReflectionMode.Off);
            if (visuals.Get(s.Name) is not { } visual) return false;
            Sources(visual.Element.Mesh, from);
            foreach (var shader in visual.Fx.Shaders.Values.Distinct())
                Source(AssetKinds.Shader, shader, from);
            var batch = new ObjectBatch(visual, (0, 0), false);
            batch.Add(new ObjectId(id), Fit(visual.Bounds, at, 0), Colors.White, new Color(1, 0, 0, 0));
            batch.Flush(World3D.Scenario);
            objectBatches.Add(batch);
            return true;
        }
        var lib = CharacterLibrary.Of(c.Render);
        if (lib.Get(CharacterFamily.Animal, s.Name) is not { } animal || animal.Look.MeshesFor(false) is not { Length: > 0 } meshes) return false;
        if (lib.Settings.Animals.Find(a => a.Name == s.Name) is { } gfx)
        {
            if (gfx.Model is { } model) Source(AssetKinds.Model, model, from);
            if (gfx.Mesh is { } mesh) Sources(mesh, from);
        }
        var characters = new CharacterBatch(animal.Look, meshes[0], 0, (0, 0));
        // fitted by its mesh's box in the bind pose: the look's bounds hold every clip's reach and leave the animal small
        var t = Fit(meshes[0].GetAabb(), at, Mathf.DegToRad(AnimalYaw));
        // the animal standing in its first clip (AnimalFeed: a new animal stands in Stand1), from the clock's start
        characters.Add(id, t, CharacterInstance.Colour(-1, null, 1), CharacterInstance.Custom(animal.ClipOf("Stand1"), false, 0));
        characters.Grow(t * animal.Look.Bounds);
        characters.Flush(World3D.Scenario);
        characterBatches.Add(characters);
        return true;
    }

    // a model file and the diffuse textures its materials name: the files a picture is drawn from
    void Sources(string reference, List<PictureSource> from)
    {
        if (Source(AssetKinds.Model, reference, from) is not { } entry) return;
        ModelAsset? model;
        try { model = c.Render.Assets.Load<object>(entry.Path, AssetKinds.Model) as ModelAsset; }
        catch (AssetLoadException) { return; }
        if (model is null) return;
        foreach (var path in model.Data.Meshes.SelectMany(m => m.Primitives).Select(p => p.Material?.Texture(SadkTextureUsage.DiffuseColor)?.Path)
                     .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase))
            Source(AssetKinds.Texture, path, from);
    }

    VfsEntry? Source(AssetKind kind, string reference, List<PictureSource> from)
    {
        if (c.Render.Find(reference, kind) is not { } entry) return null;
        from.Add(new PictureSource(kind, reference, entry));
        return entry;
    }

    // the centre of a cell in the world: on the plane square to the view, a cell one unit wide (the camera shows Rows units)
    Vector3 CellCentre(int cell)
    {
        var b = camera.Transform.Basis;
        float x = cell % Columns + 0.5f - Columns / 2f, y = Rows / 2f - (cell / Columns + 0.5f);
        return camera.Transform.Origin - b.Z * Distance + b.X * x + b.Y * y;
    }

    Transform3D Fit(Aabb box, Vector3 centre, float yaw) => PictureFraming.Fit(camera.Transform.Basis, box, centre, yaw, Fill);
}

/// <summary>
/// How the object list's studio frames a subject (<see cref="PictureStudio"/>).
/// </summary>
public static class PictureFraming
{
    /// <summary>
    /// The transform that stands a box upright in a cell one unit wide, turned by <paramref name="yaw"/> (radians, about the up
    /// axis), as large as the cell lets it be seen through a view of basis <paramref name="view"/> (orthographic): the box's
    /// corners measured across and up the view, its larger extent scaled to <paramref name="fill"/> of the cell, its middle on
    /// <paramref name="centre"/>.
    /// </summary>
    public static Transform3D Fit(Basis view, Aabb box, Vector3 centre, float yaw, float fill)
    {
        var turn = new Basis(Vector3.Up, yaw);
        Vector3 right = view.X, up = view.Y, forward = -view.Z;
        float x0 = float.MaxValue, x1 = float.MinValue, y0 = float.MaxValue, y1 = float.MinValue, z0 = float.MaxValue, z1 = float.MinValue;
        for (int i = 0; i < 8; i++)
        {
            var p = turn * box.GetEndpoint(i);
            float x = p.Dot(right), y = p.Dot(up), z = p.Dot(forward);
            x0 = Math.Min(x0, x); x1 = Math.Max(x1, x);
            y0 = Math.Min(y0, y); y1 = Math.Max(y1, y);
            z0 = Math.Min(z0, z); z1 = Math.Max(z1, z);
        }
        float s = fill / Math.Max(Math.Max(x1 - x0, y1 - y0), 0.001f);
        var middle = right * ((x0 + x1) / 2) + up * ((y0 + y1) / 2) + forward * ((z0 + z1) / 2);
        return new Transform3D(turn.Scaled(new Vector3(s, s, s)), centre - middle * s);
    }
}
