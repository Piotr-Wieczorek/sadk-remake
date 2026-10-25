using Godot;
using Sadk.Formats.Container;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// One variant of an extended mesh: a subset of the model with its own vertex block, its arrays as Godot's surface arrays
/// hold them (positions in Godot's model axes). Arrays the model does not have are null.
/// </summary>
public sealed record ExtendedVariant(Vector3[] Positions, int[] Indices, Vector3[]? Normals = null, Color[]? Colors = null,
    Vector2[]? Uvs = null, Vector2[]? Uvs2 = null);

/// <summary>
/// The model of a landscape element with <c>meshType="extended"</c> (<c>S2CG::ExtendedMeshData</c>, made by
/// <c>InstanceMeshRenderer::LoadMesh</c> S 006b9690 for mesh type 1; the install's only such element is <c>Wheatfield</c>,
/// the farms' fields, <c>LO_Wheat.KEX</c> with six tufts <c>RS_Wheat07..02</c>): not the model as it is, but a cluster of
/// <see cref="SubInstances"/> copies of its subsets scattered around the instance's origin, so one field deposit covers its
/// cell with wheat.
/// <list type="bullet">
/// <item><description><c>ExtendedMeshData::ctor</c> S 006dd7e0, called with the scatter radius 3.0 and the scale (1, 1, 1)
/// (executable constants of S 006b9690): 300 sub-instances.</description></item>
/// <item><description><c>ExtendedMeshData::Load</c> S 006dddc0: the file's meshes merged without rebasing their indices
/// (<c>CMesh::Load(path, decl, 1.0, mergeAllMeshes = true, rebaseMergedIndices = false)</c> S 0076e0d0); the variants are
/// its subsets, <c>verticesPerVariant</c> = vertices / subsets, <c>indicesPerVariant</c> = indices / subsets; each
/// sub-instance's variant is <c>Rng_ParkMillerNext(g) % subsets</c> (S 006ec350) from the generator S 0088e118, which only
/// extended meshes use and which program start seeds with 0x5432ACE0 (S 007cb190): the first extended mesh after a start
/// takes its first 300 draws, which <see cref="Layout"/> reproduces.</description></item>
/// <item><description><c>ExtendedMeshData::BuildInstancedVertices</c> S 006dd8e0: per sub-instance <c>i</c> the generator
/// is seeded with the mesh object's address plus <c>i</c> (<c>SetSeed</c> S 006ec2a0), <c>r = NextUnitFloat · 3.0</c>,
/// <c>a = NextUnitFloat · 2π</c> (S 006ec410, the float 6.2831855 at S 00882840); the variant's vertices are copied, their
/// position scaled per axis and moved by <c>(cos a · r, 0, sin a · r)</c> in the original's model axes (Godot's z is its
/// negation). The seed is the object's address plus <c>i</c> [known: S 006dd8e0 at 006dd960, <c>LEA ECX, [EDI + ESI]</c>, then
/// <c>SetSeed</c> on S 0088e118]. The address is a heap address, so the original's layout differs from run to run; here the
/// seeds are <see cref="PositionSeedBase"/> + <c>i</c> [runtime-only: the original's base is the <c>ExtendedMeshData</c> heap
/// address]. Not every base gives a layout of the original's kind: <c>SetSeed</c> sets bits of a seed with fewer than 8 set
/// bits (and clears bits of one with more than 24), so for a small base distinct seeds merge (base 0: the seeds 0..299 give
/// only 277 distinct generators); the base is chosen so that every seed has 8..24 set bits, as a heap address
/// has.</description></item>
/// <item><description><c>ExtendedMeshData::BuildInstancedIndices</c> S 006ddce0: per sub-instance the variant's
/// <c>indicesPerVariant</c> indices from its subset's first index, each plus <c>i · verticesPerVariant</c>.</description></item>
/// </list>
/// The original writes the cluster once per instance slot of a batch and puts the slot (and three bytes of the vertex's
/// place in the model's box, which <c>weed_shader.fx</c>, the only shader of an extended element, never reads) into the
/// vertex's <c>BLENDINDICES</c> [known: S 006dd8e0 writes byte 0 = the copy index and bytes 1..3 = the box-relative x, y, z;
/// S 006b7d70 declares the element as a <c>D3DCOLOR</c>; <c>shared.inc</c>'s instance shaders read only <c>indices.x</c>
/// after <c>D3DCOLORtoUBYTE4</c>, which is byte 0]; here Godot's instancing draws the copies. The original culls an instance
/// with the bounds of the unscattered mesh [known: <c>ExtendedMeshData::Load</c> S 006dddc0 takes the box before the scatter
/// and never updates it; <c>InstanceMeshRenderer::LoadMesh</c> S 006b9690 makes the bounding radius its diagonal]; Godot
/// culls the cluster by its own, scattered box (the remake's). Presentation only, no simulation state.
/// </summary>
public static class ExtendedMesh
{
    /// <summary>
    /// The sub-instances of a cluster (S 006dd7e0).
    /// </summary>
    public static int SubInstances => 300;

    /// <summary>
    /// The scatter radius S 006b9690 passes (3.0).
    /// </summary>
    public static float ScatterRadius => 3.0f;

    /// <summary>
    /// The per-axis scale S 006b9690 passes (1, 1, 1).
    /// </summary>
    public static Vector3 Scale => Vector3.One;

    /// <summary>
    /// The generator's seed at program start (S 007cb190).
    /// </summary>
    public static uint VariantSeed => 0x5432ACE0;

    /// <summary>
    /// The base of the per-sub-instance seeds: the original's is the mesh object's heap address [runtime-only, see the type];
    /// a heap-like, 8-aligned address whose seeds <c>base + i</c> (<c>i</c> &lt; 300) all have 8..24 set bits in their low 31
    /// bits (11..18), so the bit balancing of <c>SetSeed</c> S 006ec2a0 leaves each as it is and no two merge.
    /// </summary>
    public static uint PositionSeedBase => 0x0A3B4C50;

    // Math_Random_NextUnitFloat S 006ec410: (next % 1000001) / 1000000, rounded to float
    static float NextUnit(ParkMiller rng) => (float)((rng.Next() % 1000001) / 1000000.0);

    /// <summary>
    /// The cluster's layout: per sub-instance its variant (S 006dddc0) and its offset in Godot's model axes (x, z)
    /// (S 006dd8e0).
    /// </summary>
    public static (int Variant, Vector2 Offset)[] Layout(int variants, int subInstances, float radius, uint variantSeed, uint positionSeedBase)
    {
        var result = new (int, Vector2)[Math.Max(0, subInstances)];
        if (variants < 1) return result;
        var g = new ParkMiller(variantSeed);
        for (int i = 0; i < result.Length; i++) result[i].Item1 = (int)(g.Next() % (uint)variants);
        for (int i = 0; i < result.Length; i++)
        {
            var s = new ParkMiller(unchecked(positionSeedBase + (uint)i));
            float r = NextUnit(s) * radius;
            float a = NextUnit(s) * 6.2831855f;
            // (cos a · r, sin a · r) on the original's x and z; Godot's z is its negation
            result[i].Item2 = new Vector2(MathF.Cos(a) * r, -(MathF.Sin(a) * r));
        }
        return result;
    }

    /// <summary>
    /// The cluster's arrays from the model's variants (its drawn subsets in file order). The variants are cut as the
    /// original cuts the merged mesh: <c>verticesPerVariant</c> and <c>indicesPerVariant</c> are the totals over the
    /// variant count (equal subsets in the shipped model). Null when there is nothing to draw.
    /// </summary>
    public static ExtendedVariant? Build(IReadOnlyList<ExtendedVariant> variants) =>
        Build(variants, SubInstances, ScatterRadius, Scale, VariantSeed, PositionSeedBase);

    /// <inheritdoc cref="Build(IReadOnlyList{ExtendedVariant})"/>
    public static ExtendedVariant? Build(IReadOnlyList<ExtendedVariant> variants, int subInstances, float radius, Vector3 scale,
        uint variantSeed, uint positionSeedBase)
    {
        int n = variants.Count;
        if (n == 0 || subInstances < 1) return null;
        // the merged mesh: the variants' vertex blocks one after the other, their indices kept local (no rebase)
        var merged = Merge(variants);
        int vpv = merged.Positions.Length / n, ipv = merged.Indices.Length / n;
        if (vpv == 0 || ipv == 0) return null;
        var firstIndex = new int[n];
        for (int k = 1; k < n; k++) firstIndex[k] = firstIndex[k - 1] + variants[k - 1].Indices.Length;
        var layout = Layout(n, subInstances, radius, variantSeed, positionSeedBase);

        int vc = vpv * subInstances;
        var positions = new Vector3[vc];
        var normals = merged.Normals is null ? null : new Vector3[vc];
        var colors = merged.Colors is null ? null : new Color[vc];
        var uvs = merged.Uvs is null ? null : new Vector2[vc];
        var uvs2 = merged.Uvs2 is null ? null : new Vector2[vc];
        var indices = new int[ipv * subInstances];
        for (int i = 0; i < subInstances; i++)
        {
            var (variant, offset) = layout[i];
            int src = variant * vpv, dst = i * vpv;
            for (int v = 0; v < vpv; v++)
            {
                var p = merged.Positions[src + v] * scale;
                positions[dst + v] = new Vector3(p.X + offset.X, p.Y, p.Z + offset.Y);
                if (normals is not null) normals[dst + v] = merged.Normals![src + v];
                if (colors is not null) colors[dst + v] = merged.Colors![src + v];
                if (uvs is not null) uvs[dst + v] = merged.Uvs![src + v];
                if (uvs2 is not null) uvs2[dst + v] = merged.Uvs2![src + v];
            }
            for (int j = 0; j < ipv; j++) indices[i * ipv + j] = merged.Indices[firstIndex[variant] + j] + dst;
        }
        return new ExtendedVariant(positions, indices, normals, colors, uvs, uvs2);
    }

    // CMesh::Load with mergeAllMeshes and without rebasing (S 0076e0d0): vertices appended, indices as the subsets hold them
    static ExtendedVariant Merge(IReadOnlyList<ExtendedVariant> variants)
    {
        T[]? Join<T>(Func<ExtendedVariant, T[]?> pick) =>
            variants.All(v => pick(v) is not null) ? variants.SelectMany(v => pick(v)!).ToArray() : null;
        return new ExtendedVariant(Join(v => v.Positions)!, Join(v => v.Indices)!, Join(v => v.Normals),
            Join(v => v.Colors), Join(v => v.Uvs), Join(v => v.Uvs2));
    }
}
