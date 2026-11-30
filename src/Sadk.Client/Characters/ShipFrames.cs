using Godot;
using Sadk.Formats.Gltf;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Where <see cref="ShipFeed"/> puts the frames of the ships on the slipway (<see cref="ShipFrames"/> draws them; a test
/// records the calls).
/// </summary>
public interface IShipFrameTarget
{
    /// <summary>
    /// Shows the frame of a ship of the tribe <paramref name="type"/> at <paramref name="pose"/> (the hull's place and heading),
    /// lifted by the standing swell of the ship's phase <paramref name="phase"/> (<see cref="ShipFrames.Lift"/>); returns the
    /// frame's subset count, or 0 when the tribe has no frame (nothing is drawn then).
    /// </summary>
    int Add(long id, string type, CharacterPose pose, float phase);

    /// <summary>
    /// Draws the frame's subsets <c>0 .. stage − 1</c>.
    /// </summary>
    void SetStage(long id, int stage);

    /// <summary>
    /// Takes a ship's frame away (the ship was finished or removed).
    /// </summary>
    void Remove(long id);
}

/// <summary>
/// The frames of the ships on the slipway (<c>ShipMgr::RenderVisibleShips</c> S 00697e70, animation-models.md §3.17): per tribe
/// the <c>frame</c> mesh of <c>ships.xml &lt;Ship&gt;</c>, merged from its meshes <c>"0" .. "N − 1"</c> into one surface with
/// the subset index in <c>CUSTOM0.x</c> (<see cref="ShipConstruction.SubsetOrder"/>; loaded with the ship's scale and merged,
/// <c>ShipMgr::LoadFromXml</c> S 00698cb0), textured with the first texture of the file's first mesh (<c>frameTexture</c>,
/// the same loader) and drawn with <c>characters/ship_frame.gdshader</c> (<c>ships.fx</c> pass <c>RenderFrame</c>). A frame
/// stands where its ship stands, on the ship's world matrix (the yaw and the lift of the frozen swell); one
/// <c>MeshInstance3D</c> per ship on the slipway, its stage a copy of the frame's material per stage (<c>Look.At</c>, shared by the
/// frames at that stage; no instance uniform, renderer.md §7.4).
/// </summary>
public sealed class ShipFrames : IShipFrameTarget
{
    /// <summary>
    /// The lift of a ship on the slipway above the water level: <c>(sin(phase) + 1) · 0.06</c> with the ship's phase standing
    /// still (<c>Ship::UpdateVisuals</c> S 006a5cc0 adds the lift whether or not the ship is finished; <see cref="ShipSwell"/>),
    /// as <c>characters/ship.gdshader</c> lifts the hull.
    /// </summary>
    public static float Lift(float phase) => (MathF.Sin(phase) + 1) * 0.06f;

    sealed class Look
    {
        public required ArrayMesh Mesh;
        public required int Stages;
        public required float Scale;
        readonly Dictionary<int, Material?> byStage = new();

        // the frame's material showing its first stages: a copy per stage
        public Material? At(int stage)
        {
            if (byStage.TryGetValue(stage, out var m)) return m;
            m = null;
            if (Mesh.SurfaceGetMaterial(0) is ShaderMaterial shared)
            {
                var copy = (ShaderMaterial)shared.Duplicate();
                copy.SetShaderParameter("stage", (float)stage);
                m = copy;
            }
            byStage[stage] = m;
            return m;
        }
    }

    // the look each frame is drawn with
    readonly Dictionary<long, Look> frameLooks = new();

    readonly CharacterLibrary library;
    readonly Node3D parent;
    readonly Dictionary<string, Look?> looks = new(StringComparer.Ordinal);
    readonly Dictionary<long, MeshInstance3D> frames = new();
    Shader? shader;
    bool shaderTried;

    /// <summary>
    /// Frames drawn from <paramref name="library"/>'s <c>ships.xml</c>, as children of <paramref name="parent"/>.
    /// </summary>
    public ShipFrames(CharacterLibrary library, Node3D parent)
    {
        this.library = library;
        this.parent = parent;
    }

    /// <summary>
    /// The frames shown.
    /// </summary>
    public int Count => frames.Count;

    public int Add(long id, string type, CharacterPose pose, float phase)
    {
        Remove(id);
        if (LookOf(type) is not { } look) return 0;
        float s = look.Scale;
        var node = new MeshInstance3D
        {
            Name = $"ShipFrame{id}", Mesh = look.Mesh,
            // the ship's world matrix: the heading as the character layer turns it (a Direct3D RotationY is a Godot turn by
            // its negative), the model scale, the lift of the frozen swell
            Transform = new Transform3D(new Basis(Vector3.Up, -pose.Heading).Scaled(new Vector3(s, s, s)), pose.Position + new Vector3(0, Lift(phase), 0)),
        };
        node.SetSurfaceOverrideMaterial(0, look.At(0));
        parent.AddChild(node);
        frames[id] = node;
        frameLooks[id] = look;
        return look.Stages;
    }

    public void SetStage(long id, int stage)
    {
        if (frames.TryGetValue(id, out var node) && frameLooks.TryGetValue(id, out var look)) node.SetSurfaceOverrideMaterial(0, look.At(stage));
    }

    public void Remove(long id)
    {
        frameLooks.Remove(id);
        if (!frames.Remove(id, out var node)) return;
        node.GetParent()?.RemoveChild(node);
        node.QueueFree();
    }

    /// <summary>
    /// Takes every frame away.
    /// </summary>
    public void Clear()
    {
        foreach (var id in frames.Keys.ToList()) Remove(id);
    }

    Look? LookOf(string tribe)
    {
        if (looks.TryGetValue(tribe, out var known)) return known;
        Look? look = null;
        if (library.Settings.Ships.Find(s => s.Tribe == tribe) is not { } gfx) library.Report($"ship {tribe}: no <Ship tribe> in ships.xml: no frame");
        else if (gfx.Frame is null) library.Report($"ship {tribe}: no frame in ships.xml: none drawn");
        else if (library.LoadModel(gfx.Frame) is { } model && Build(tribe, gfx.Frame, model.Data, gfx.Scale) is { } built) look = built;
        looks[tribe] = look;
        return look;
    }

    Look? Build(string tribe, string file, SadkModel model, float scale)
    {
        var meshes = model.Meshes;
        if (meshes.Count == 0) { library.Report($"ship {tribe}: frame {file} has no mesh"); return null; }
        // frameTexture: the first texture entry of subset 0, which carries the file's mesh 0's material (S 00698cb0)
        var path = meshes[0].Primitives.FirstOrDefault(p => p.Material is not null)?.Material?.Textures.FirstOrDefault()?.Path;
        if (path is null || library.Context.Texture(path) is not { } tex) { library.Report($"ship {tribe}: frame {file}: texture of subset 0 missing: no frame"); return null; }
        if (shader is null && !shaderTried)
        {
            shaderTried = true;
            shader = library.LoadShaderFile("shaders/characters/ship_frame.gdshader");
        }
        if (shader is null) return null;

        var order = ShipConstruction.SubsetOrder(meshes.Select(m => m.Name).ToList());
        var pos = new List<Vector3>();
        var nrm = new List<Vector3>();
        var uv = new List<Vector2>();
        var stage = new List<float>();
        var idx = new List<int>();
        for (int k = 0; k < order.Length; k++)
        {
            var m = meshes[order[k]];
            int start = pos.Count;
            pos.AddRange(m.Positions.Select(p => new Vector3(p.X, p.Y, p.Z)));
            nrm.AddRange(m.Normals?.Select(n => new Vector3(n.X, n.Y, n.Z)) ?? Enumerable.Repeat(Vector3.Up, m.VertexCount));
            uv.AddRange(m.TexCoords.Count > 0 ? m.TexCoords[0].Select(t => new Vector2(t.X, t.Y)) : Enumerable.Repeat(Vector2.Zero, m.VertexCount));
            stage.AddRange(Enumerable.Repeat((float)k, m.VertexCount));
            foreach (var p in m.Primitives) idx.AddRange(p.Indices.Select(i => start + (int)i));
        }
        if (idx.Count == 0) { library.Report($"ship {tribe}: frame {file} has no triangles"); return null; }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pos.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = nrm.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV] = uv.ToArray();
        arrays[(int)Mesh.ArrayType.Custom0] = stage.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = idx.ToArray();
        var mesh = new ArrayMesh { ResourceName = $"ship {tribe}:frame" };
        MeshSurfaces.Add(mesh, Mesh.PrimitiveType.Triangles, arrays,
            (Mesh.ArrayFormat)((long)Mesh.ArrayCustomFormat.RFloat << (int)Mesh.ArrayFormat.FormatCustom0Shift));
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("albedo_tex", tex);
        // the original's frame normals are 1 / scale long (loaded scaled, ships.fx Frame_VertexShader_2_0 takes them through
        // the unscaled world matrix); the instance matrix here carries the scale, so the normal is scaled back twice
        float s = Math.Max(scale, 1e-6f);
        material.SetShaderParameter("normal_scale", (model.Source?.UnitScale ?? 1f) / (s * s));
        mesh.SurfaceSetMaterial(0, material);
        return new Look { Mesh = mesh, Stages = order.Length, Scale = scale };
    }
}
