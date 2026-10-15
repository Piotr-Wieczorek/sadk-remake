using Godot;
using Sadk.Formats.Kex;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Formats.Settings;

namespace Sadk.Viewer.Map;

/// <summary>
/// Buildings and settlers placed on a map by hand, to see how they sit in it (the testbed's experiment; a match gets
/// them from the simulation). Buildings as BuildingRenderer draws them (rendering.md §3.9): at the centre vertex of
/// their cell at its height, turned about Y by the type's heading (-30 degrees for every shipped type), the house with
/// house_shader.fx's light map and the colour-map variation of its instance number, the GROUND mesh laid onto the
/// terrain triangles under it 0.01 above them. Settlers as the character manager draws them (animation-models.md
/// §3.14, §3.15): <c>&lt;Characters scale&gt;</c> 1.2, the meshes of their levels of detail (up to four) switched by the camera
/// distance against lod0Range .. lod2Range, a palette of their own, the owner's colour on the cloth, the <c>Stand</c> animation.
/// </summary>
public sealed class Placement
{
    readonly MapGeometry g;
    readonly GameSettings settings;
    readonly PropertyScripts props;
    readonly GameInstall install;
    public readonly Node3D Root = new() { Name = "Placed" };
    public readonly List<string> Log = new();
    readonly Dictionary<string, (Node3D? Model, List<ShaderMaterial> Houses)> buildingTemplates = new();
    readonly Dictionary<string, Node3D?> settlerTemplates = new();
    int nextInstanceId = 1;                       // BuildingRenderer's 1-based instance slots, in creation order
    readonly Random random = new(7);
    public int Buildings { get; private set; }
    public int Settlers { get; private set; }
    public Vector3? FirstSettler { get; private set; }

    // settler_config.xml <Characters scale lod0Range lod1Range lod2Range> (shipped values)
    const float SettlerScale = 1.2f;
    static readonly float[] LodRanges = { 30, 40, 60 };

    public Placement(MapGeometry geo, GameSettings settings, PropertyScripts props, GameInstall install)
    {
        g = geo; this.settings = settings; this.props = props; this.install = install;
        Subjects.Load(settings, Log);
        Root.TreeExiting += FreeTemplates;
    }

    /// <summary>
    /// The templates are kept outside the tree for the next placement; freed with the map.
    /// </summary>
    void FreeTemplates()
    {
        foreach (var t in buildingTemplates.Values) t.Model?.Free();
        foreach (var t in settlerTemplates.Values) t?.Free();
        buildingTemplates.Clear(); settlerTemplates.Clear();
    }

    public void Clear()
    {
        foreach (var c in Root.GetChildren()) c.QueueFree();
        Buildings = Settlers = 0;
        FirstSettler = null;
    }

    /// <summary>
    /// The tribe of a map player slot by name (tribes.lua: Bavarian, Egyptian, Scots); Bavarian when unknown.
    /// </summary>
    public string TribeOf(int slot) => TribeName(TribeId(slot)) ?? "Bavarian";

    int TribeId(int slot) => slot < g.Map.Info.Players.Length ? g.Map.Info.Players[slot].Tribe : 0;
    string? TribeName(int id) => props.Get("tp", id)?.Name is { } n && n.Length > 0 ? n : null;

    /// <summary>
    /// A headquarters at every start position, in its slot's tribe (or <c>tribe</c> for all) and colour, with <c>settlers</c>
    /// settlers of that tribe standing in a ring around it.
    /// </summary>
    public void HeadquartersAtStarts(int settlers, string? tribeForAll = null)
    {
        var info = g.Map.Info;
        for (int k = 0; k < info.StartPositions.Count; k++)
        {
            string tribe = tribeForAll ?? TribeOf(k);
            int colour = k < info.Players.Length ? info.Players[k].Colour : k;
            var cell = info.StartPositions[k];
            Log.Add($"start {k} at cell {cell.X}, {cell.Y}: {tribe}" + (TribeName(TribeId(k)) is null ? $" (tribe id {TribeId(k):x8} unknown)" : "") + $", colour {colour}");
            if (settings.Buildings.TryGetValue(tribe + "_Castle", out var castle)) PlaceBuilding(castle, cell);
            if (Subjects.Colours is not { } c) continue;
            var defs = c.Characters.Where(d => d.Name.StartsWith(tribe + "_", StringComparison.Ordinal)).ToList();
            if (defs.Count == 0) continue;
            var ring = Ring(cell, 3, 6).ToList();
            for (int i = 0; i < settlers && i < ring.Count; i++)
                PlaceSettler(defs[i % defs.Count], ring[i], colour);
        }
    }

    /// <summary>
    /// Cells at a distance of r0 .. r1 cells around a centre, on land, in a shuffled order.
    /// </summary>
    IEnumerable<Cell> Ring(Cell c, int r0, int r1)
    {
        var cells = new List<Cell>();
        for (int y = c.Y - r1; y <= c.Y + r1; y++)
            for (int x = c.X - r1; x <= c.X + r1; x++)
            {
                if (!g.Map.InMap(x, y)) continue;
                int d = Math.Max(Math.Abs(x - c.X), Math.Abs(y - c.Y));
                if (d < r0 || d > r1) continue;
                var (vx, vy) = S2mMap.CellVertex(x, y);
                if (g.Map.HeightAt(vx, vy) <= g.SeaLevel) continue;
                cells.Add(new Cell(x, y));
            }
        return cells.OrderBy(_ => random.Next());
    }

    public void PlaceBuilding(BuildingGfx b, Cell cell)
    {
        var (template, houses) = BuildingTemplate(b);
        if (template is null) return;
        var holder = new Node3D { Name = b.Name };
        // D3DX RotationY(heading) in the left-handed world is a rotation by -heading about Godot's Y
        holder.Transform = new Transform3D(new Basis(Vector3.Up, -Mathf.DegToRad(b.Heading)), g.CellCenter(cell));
        var model = (Node3D)template.Duplicate();
        holder.AddChild(model);
        Root.AddChild(holder);
        // the colour-map variation of this instance (its own copies of the house materials)
        float offset = Subjects.ColorMapOffset(settings, nextInstanceId++);
        foreach (var mi in AllMeshes(model))
        {
            if (mi.Name == "GROUND") { mi.Visible = false; continue; }      // replaced by the decal laid on the terrain
            for (int i = 0; i < mi.Mesh.GetSurfaceCount(); i++)
                if (mi.Mesh.SurfaceGetMaterial(i) is ShaderMaterial sm && houses.Contains(sm))
                {
                    var own = (ShaderMaterial)sm.Duplicate();
                    own.SetShaderParameter("color_map_offset", offset);
                    mi.SetSurfaceOverrideMaterial(i, own);
                }
        }
        if (FindMesh(model, "GROUND") is { } groundMesh)
        {
            var decal = GroundDecal(groundMesh, holder.Transform * Below(holder, groundMesh));
            Root.AddChild(decal);
            if (Buildings == 0) Log.Add($"ground decal of {b.Name}: {decal.Mesh.GetFaces().Length / 3} triangles");
        }
        else if (Buildings == 0) Log.Add($"{b.Name}: no GROUND mesh");
        Buildings++;
    }

    (Node3D? Model, List<ShaderMaterial> Houses) BuildingTemplate(BuildingGfx b)
    {
        if (buildingTemplates.TryGetValue(b.Name, out var t)) return t;
        var houses = new List<ShaderMaterial>();
        Node3D? model = null;
        try
        {
            var file = KexReader.Load(settings.Resolve(b.Mesh));
            model = KexScene.Build(file, file.Skeletons.FirstOrDefault(), install, Log, 1f,
                Subjects.BuildingMaterials(file, settings, install, Log, houses), rigid: true);
        }
        catch (Exception e) { Log.Add($"building {b.Name}: {e.Message}"); }
        return buildingTemplates[b.Name] = (model, houses);
    }

    /// <summary>
    /// GroundDecalMesh::Build S 006da2a0: the GROUND mesh in world space, clipped against every terrain triangle under
    /// it and laid on them, each vertex at the terrain height + 0.01; lit with the terrain triangle's normal.
    /// </summary>
    MeshInstance3D GroundDecal(MeshInstance3D ground, Transform3D toWorld)
    {
        var verts = new List<Vector3>(); var uvs = new List<Vector2>(); var normals = new List<Vector3>();
        var mesh = ground.Mesh;
        Material? material = null;
        for (int s = 0; s < mesh.GetSurfaceCount(); s++)
        {
            material ??= mesh.SurfaceGetMaterial(s);
            var arrays = mesh.SurfaceGetArrays(s);
            var pos = (Vector3[])arrays[(int)Mesh.ArrayType.Vertex];
            var uv = arrays[(int)Mesh.ArrayType.TexUV].VariantType == Variant.Type.Nil ? new Vector2[pos.Length] : (Vector2[])arrays[(int)Mesh.ArrayType.TexUV];
            var idx = (int[])arrays[(int)Mesh.ArrayType.Index];
            for (int k = 0; k + 2 < idx.Length; k += 3)
            {
                Vector3 a = toWorld * pos[idx[k]], b = toWorld * pos[idx[k + 1]], c = toWorld * pos[idx[k + 2]];
                Vector2 ua = uv[idx[k]], ub = uv[idx[k + 1]], uc = uv[idx[k + 2]];
                float x0 = Math.Min(a.X, Math.Min(b.X, c.X)), x1 = Math.Max(a.X, Math.Max(b.X, c.X));
                float z0 = Math.Min(a.Z, Math.Min(b.Z, c.Z)), z1 = Math.Max(a.Z, Math.Max(b.Z, c.Z));
                foreach (var (ta, tb, tc) in g.TerrainTriangles(x0, z0, x1, z1))
                {
                    var poly = Clip(new List<Vector2> { new(a.X, a.Z), new(b.X, b.Z), new(c.X, c.Z) }, ta, tb, tc);
                    if (poly.Count < 3) continue;
                    var n = (tb - ta).Cross(tc - ta).Normalized();
                    if (n.Y < 0) n = -n;
                    for (int p = 1; p + 1 < poly.Count; p++)
                        foreach (var q in new[] { poly[0], poly[p], poly[p + 1] })
                        {
                            verts.Add(new Vector3(q.X, PlaneY(ta, tb, tc, q) + 0.01f, q.Y));
                            uvs.Add(Bary(new(a.X, a.Z), new(b.X, b.Z), new(c.X, c.Z), q, ua, ub, uc));
                            normals.Add(n);
                        }
                }
            }
        }
        var am = new ArrayMesh();
        if (verts.Count > 0)
        {
            var arr = new Godot.Collections.Array();
            arr.Resize((int)Mesh.ArrayType.Max);
            // every triangle facing up in Godot's clockwise front-face order
            var v = verts.ToArray(); var u = uvs.ToArray(); var nn = normals.ToArray();
            for (int i = 0; i + 2 < v.Length; i += 3)
                if ((v[i + 1] - v[i]).Cross(v[i + 2] - v[i]).Y > 0) { (v[i + 1], v[i + 2]) = (v[i + 2], v[i + 1]); (u[i + 1], u[i + 2]) = (u[i + 2], u[i + 1]); }
            arr[(int)Mesh.ArrayType.Vertex] = v; arr[(int)Mesh.ArrayType.TexUV] = u; arr[(int)Mesh.ArrayType.Normal] = nn;
            am.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arr);
            if (material?.Duplicate() is ShaderMaterial own)
            {
                own.SetShaderParameter("normal_scale", 1f);                  // world space, unit normals
                am.SurfaceSetMaterial(0, own);
            }
        }
        return new MeshInstance3D { Name = "Decal", Mesh = am, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
    }

    /// <summary>
    /// Sutherland-Hodgman: the polygon (x, z) clipped to the triangle's three half planes.
    /// </summary>
    static List<Vector2> Clip(List<Vector2> poly, Vector3 a, Vector3 b, Vector3 c)
    {
        Vector2 A = new(a.X, a.Z), B = new(b.X, b.Z), C = new(c.X, c.Z);
        float area = Cross(B - A, C - A);
        foreach (var (p, q) in new[] { (A, B), (B, C), (C, A) })
        {
            if (poly.Count == 0) break;
            var output = new List<Vector2>();
            float Side(Vector2 v) => Cross(q - p, v - p) * Math.Sign(area);
            for (int i = 0; i < poly.Count; i++)
            {
                Vector2 cur = poly[i], prev = poly[(i + poly.Count - 1) % poly.Count];
                float sc = Side(cur), sp = Side(prev);
                if (sc >= 0)
                {
                    if (sp < 0) output.Add(prev + (cur - prev) * (sp / (sp - sc)));
                    output.Add(cur);
                }
                else if (sp >= 0) output.Add(prev + (cur - prev) * (sp / (sp - sc)));
            }
            poly = output;
        }
        return poly;
    }

    static float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;

    static float PlaneY(Vector3 a, Vector3 b, Vector3 c, Vector2 q)
    {
        var w = BaryWeights(new(a.X, a.Z), new(b.X, b.Z), new(c.X, c.Z), q);
        return w.X * a.Y + w.Y * b.Y + w.Z * c.Y;
    }

    static Vector3 BaryWeights(Vector2 a, Vector2 b, Vector2 c, Vector2 q)
    {
        float d = Cross(b - a, c - a);
        if (MathF.Abs(d) < 1e-12f) return new Vector3(1, 0, 0);
        float wb = Cross(q - a, c - a) / d, wc = Cross(b - a, q - a) / d;
        return new Vector3(1 - wb - wc, wb, wc);
    }

    static Vector2 Bary(Vector2 a, Vector2 b, Vector2 c, Vector2 q, Vector2 ua, Vector2 ub, Vector2 uc)
    {
        var w = BaryWeights(a, b, c, q);
        return ua * w.X + ub * w.Y + uc * w.Z;
    }

    public void PlaceSettler(SettlerDef def, Cell cell, int colour)
    {
        var template = SettlerTemplate(def);
        if (template is null) return;
        var n = (Node3D)template.Duplicate();
        n.Position = g.CellCenter(cell);
        n.Rotate(Vector3.Up, (float)random.NextDouble() * Mathf.Tau);
        Root.AddChild(n);
        FirstSettler ??= n.Position;
        // one palette per settler, in creation order, and the owner's colour
        var material = Subjects.SettlerMaterial(def, settings, Log, Subjects.PlayerColour(colour));
        // the baked normal length of the template's import (KexScene.AddMeshes)
        if (AllMeshes(n).FirstOrDefault()?.Mesh.SurfaceGetMaterial(0) is ShaderMaterial built)
            material.SetShaderParameter("normal_scale", built.GetShaderParameter("normal_scale"));
        foreach (var mi in AllMeshes(n)) mi.MaterialOverride = material;
        if (n.GetNodeOrNull<AnimationPlayer>("Model/Player") is { } p && p.HasAnimation("stand"))
        {
            p.Play("stand");
            p.Seek(random.NextDouble() * p.CurrentAnimationLength, true);
        }
        Settlers++;
    }

    Node3D? SettlerTemplate(SettlerDef def)
    {
        if (settlerTemplates.TryGetValue(def.Name, out var t)) return t;
        Node3D? holder = null;
        try
        {
            var modelFile = KexReader.Load(settings.Resolve("[data]\\character\\models\\settler_model.KEX"));
            var skel = modelFile.Skeletons[0];
            var meshes = def.Meshes.Select(m => KexReader.Load(settings.Resolve(m))).ToList();
            // the meshes' own textures are not used (each settler gets its material below); placeholders keep the
            // import from loading them
            KexScene.MaterialHook placeholder = (_, _) => new ShaderMaterial { Shader = ShaderFiles.Settler };
            var model = KexScene.Build(meshes[0], skel, install, Log, SettlerScale, placeholder);
            var skeleton = model.GetNode<Skeleton3D>(KexScene.SkeletonNode);
            // the levels of detail: all on the same bones, switched by the camera distance (CCharacter::UpdateLod)
            var lods = new List<List<MeshInstance3D>> { AllMeshes(model).ToList() };
            for (int k = 1; k < meshes.Count; k++) lods.Add(KexScene.AddMeshes(model, skeleton, skel, meshes[k], install, Log, SettlerScale, placeholder));
            for (int k = 0; k < lods.Count; k++)
                foreach (var mi in lods[k])
                {
                    mi.VisibilityRangeBegin = k == 0 ? 0 : LodRanges[k - 1];
                    mi.VisibilityRangeEnd = k == lods.Count - 1 || k >= LodRanges.Length ? 0 : LodRanges[k];
                }
            var stand = KexReader.Load(settings.Resolve("[data]\\character\\animations\\male_idle00.KEX"));
            var anim = stand.Animations.FirstOrDefault(a => a.Name == skel.Name) ?? stand.Animations.FirstOrDefault();
            if (anim is not null)
            {
                var player = new AnimationPlayer { Name = "Player" };
                model.AddChild(player);
                var lib = new AnimationLibrary();
                lib.AddAnimation("stand", KexScene.BuildAnimation(anim, skel, KexScene.SkeletonNode));
                player.AddAnimationLibrary("", lib);
            }
            holder = new Node3D { Name = def.Name };
            holder.AddChild(model);
        }
        catch (Exception e) { Log.Add($"settler {def.Name}: {e.Message}"); }
        return settlerTemplates[def.Name] = holder;
    }

    static IEnumerable<MeshInstance3D> AllMeshes(Node n)
    {
        foreach (var c in n.GetChildren())
        {
            if (c is MeshInstance3D mi) yield return mi;
            foreach (var d in AllMeshes(c)) yield return d;
        }
    }

    static MeshInstance3D? FindMesh(Node n, string name) => AllMeshes(n).FirstOrDefault(m => m.Name == name);

    /// <summary>
    /// The transform of a node relative to one of its ancestors.
    /// </summary>
    static Transform3D Below(Node ancestor, Node3D n)
    {
        var t = Transform3D.Identity;
        for (Node? p = n; p is not null && p != ancestor; p = p.GetParent())
            if (p is Node3D p3) t = p3.Transform * t;
        return t;
    }
}
