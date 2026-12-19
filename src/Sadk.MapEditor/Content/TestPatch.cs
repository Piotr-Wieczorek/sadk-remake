using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Formats.Images;
using Sadk.Formats.Settings;
using Sadk.Presentation.Rendering;

namespace Core.MapEditor.Content;

/// <summary>
/// The test patch of New texture and of Ground looks (docs/remake/map-editor.md §4.4, §4.5): a texture drawn on the ground around the
/// view's centre before it is kept, through a look's terrain shader with the pattern's uniforms (<see cref="TerrainPatternMaterial"/>),
/// so it looks as it will on the map: a new texture through its look's shader, a texture of the map through a look being written
/// (<see cref="ShowPattern"/>, whose shader <see cref="SetShader"/> swaps). Only a picture over the ground: the map is not changed. Gone
/// when the dialog closes.
/// </summary>
internal sealed class TestPatch : IDisposable
{
    /// <summary>
    /// How many cells the patch reaches from the view's centre.
    /// </summary>
    public const int Radius = 8;

    // over the terrain's own triangles (whose levels of detail lie a little off the smooth surface sampled here)
    const float Lift = 0.12f;
    // vertices per cell along each axis
    const int Steps = 4;

    readonly EditorContext c;
    MeshInstance3D? node;
    ShaderMaterial? material;

    public TestPatch(EditorContext c) => this.c = c;

    /// <summary>
    /// Shows the texture of the images around the view's centre (a picture shown before replaced); false with a note when its look has no
    /// shader.
    /// </summary>
    public bool Show(TextureImages images, OwnTexture values, out string? problem)
    {
        Hide();
        problem = null;
        var types = TerrainTypes.Read(c.Render.Document(TerrainTypes.Path));
        if (types.Get(values.Type) is not { } type)
        {
            problem = $"type {values.Type}: no entry in {TerrainTypes.Path}";
            return false;
        }
        Shader shader;
        try { shader = c.Render.Assets.Load<Shader>(type.Solid, AssetKinds.Shader); }
        catch (AssetLoadException e)
        {
            problem = e.Message;
            return false;
        }
        var pattern = new TerrainPattern
        {
            Name = "test", Type = values.Type, Transition = values.Transition, ParallaxHeight = values.Depth,
            TexScale = [values.TexScale, values.TexScale], NrmScale = [values.NrmScale, values.NrmScale],
        };
        return Place(shader, pattern, Texture(images.Picture, false), images.Normal is { } n ? Texture(n, true) : null,
            images.Depth is { } d ? Texture(d, false) : null, type.EnvironmentCube);
    }

    /// <summary>
    /// Shows a pattern of the map's terrain (its own pictures, an alias's base's) around the view's centre through a shader, the one of a
    /// look being written; false when its picture is missing or the view's centre is off the map.
    /// </summary>
    public bool ShowPattern(TerrainPattern pattern, Shader shader, bool environmentCube)
    {
        Hide();
        var source = pattern.Alias is not null && c.Shown.Settings.Patterns.Find(x => x.Name == pattern.Alias) is { } a ? a : pattern;
        if (c.Render.Texture(source.Texture) is not { } diffuse) return false;
        return Place(shader, pattern, diffuse, c.Render.Texture(source.Normal), c.Render.Texture(source.Depth), environmentCube);
    }

    /// <summary>
    /// Draws the patch shown through another shader (nothing without one shown).
    /// </summary>
    public void SetShader(Shader shader)
    {
        if (material is not null && node is not null && GodotObject.IsInstanceValid(node)) material.Shader = shader;
    }

    /// <summary>
    /// Whether a patch is shown.
    /// </summary>
    public bool Shown => node is not null && GodotObject.IsInstanceValid(node);

    bool Place(Shader shader, TerrainPattern pattern, Texture2D diffuse, Texture2D? normal, Texture2D? depth, bool environmentCube)
    {
        var m = new ShaderMaterial { Shader = shader, RenderPriority = DrawOrder.TerrainSolid };
        TerrainPatternMaterial.Set(m, pattern, diffuse, normal, depth);
        if (environmentCube)
        {
            var cube = c.Render.Cubemap(c.Shown.Settings.EnvironmentCube);
            m.SetShaderParameter("has_env_cube", cube is not null);
            if (cube is not null) m.SetShaderParameter("env_cube", cube);
        }
        var mesh = Mesh(c.Geometry, c.Camera.Focus);
        if (mesh is null) return false;
        mesh.SurfaceSetMaterial(0, m);
        material = m;
        node = new MeshInstance3D { Name = "ContentTestPatch", Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
        c.Marks.AddChild(node);
        return true;
    }

    /// <summary>
    /// Takes the patch away.
    /// </summary>
    public void Hide()
    {
        if (node is not null && GodotObject.IsInstanceValid(node)) node.QueueFree();
        node = null;
        material = null;
    }

    public void Dispose() => Hide();

    static ImageTexture Texture(RgbaImage image, bool normal)
    {
        var img = Image.CreateFromData(image.Width, image.Height, false, Image.Format.Rgba8, image.Pixels);
        img.GenerateMipmaps(normal);
        return ImageTexture.CreateFromImage(img);
    }

    // a grid over the cells around the focus, on the smooth surface, in the terrain's vertex layout: the morph target is the vertex
    // itself and lies past every blend distance (CUSTOM0, CUSTOM1), level 0 (UV.x)
    static ArrayMesh? Mesh(MapGeometry g, Vector3 focus)
    {
        var (x0, x1, z0, z1) = g.Extent;
        float half = Radius * g.StepX;
        float ax = Math.Max(Math.Min(x0, x1), focus.X - half), bx = Math.Min(Math.Max(x0, x1), focus.X + half);
        float az = Math.Max(Math.Min(z0, z1), focus.Z - half), bz = Math.Min(Math.Max(z0, z1), focus.Z + half);
        if (bx <= ax || bz <= az) return null;
        int nx = Math.Max(2, (int)((bx - ax) / g.StepX * Steps) + 1), nz = Math.Max(2, (int)((bz - az) / g.StepX * Steps) + 1);
        var pos = new Vector3[nx * nz];
        var nrm = new Vector3[nx * nz];
        var tan = new float[nx * nz * 4];
        var custom0 = new float[nx * nz * 4];
        var custom1 = new float[nx * nz * 4];
        var colour = new Color[nx * nz];
        var uv = new Vector2[nx * nz];
        for (int j = 0; j < nz; j++)
            for (int i = 0; i < nx; i++)
            {
                int k = j * nx + i;
                float x = ax + (bx - ax) * i / (nx - 1), z = az + (bz - az) * j / (nz - 1);
                var p = new Vector3(x, g.HeightAt(x, z) + Lift, z);
                var n = g.PlaneNormalAt(x, z) ?? Vector3.Up;
                var t = n.Cross(Vector3.Right).Cross(n).Normalized();
                pos[k] = p;
                nrm[k] = n;
                (tan[k * 4], tan[k * 4 + 1], tan[k * 4 + 2], tan[k * 4 + 3]) = (t.X, t.Y, t.Z, 1);
                (custom0[k * 4], custom0[k * 4 + 1], custom0[k * 4 + 2], custom0[k * 4 + 3]) = (p.X, p.Y, p.Z, 1e9f);
                (custom1[k * 4], custom1[k * 4 + 1], custom1[k * 4 + 2], custom1[k * 4 + 3]) = (n.X, n.Y, n.Z, 2e9f);
                colour[k] = Colors.White;
            }
        var index = new int[(nx - 1) * (nz - 1) * 6];
        int at = 0;
        for (int j = 0; j < nz - 1; j++)
            for (int i = 0; i < nx - 1; i++)
            {
                int a = j * nx + i, b = a + 1, d = a + nx, e = d + 1;
                // clockwise seen from above: Godot's front faces
                (index[at], index[at + 1], index[at + 2], index[at + 3], index[at + 4], index[at + 5]) = (a, b, d, b, e, d);
                at += 6;
            }
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = pos;
        arrays[(int)Godot.Mesh.ArrayType.Normal] = nrm;
        arrays[(int)Godot.Mesh.ArrayType.Tangent] = tan;
        arrays[(int)Godot.Mesh.ArrayType.Color] = colour;
        arrays[(int)Godot.Mesh.ArrayType.TexUV] = uv;
        arrays[(int)Godot.Mesh.ArrayType.Custom0] = custom0;
        arrays[(int)Godot.Mesh.ArrayType.Custom1] = custom1;
        arrays[(int)Godot.Mesh.ArrayType.Index] = index;
        var flags = (Godot.Mesh.ArrayFormat)((long)Godot.Mesh.ArrayCustomFormat.RgbaFloat << (int)Godot.Mesh.ArrayFormat.FormatCustom0Shift)
                    | (Godot.Mesh.ArrayFormat)((long)Godot.Mesh.ArrayCustomFormat.RgbaFloat << (int)Godot.Mesh.ArrayFormat.FormatCustom1Shift);
        var mesh = new ArrayMesh();
        MeshSurfaces.Add(mesh, Godot.Mesh.PrimitiveType.Triangles, arrays, flags);
        return mesh;
    }
}
