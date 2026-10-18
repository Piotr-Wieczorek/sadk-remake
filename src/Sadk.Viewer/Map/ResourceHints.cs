using Godot;
using Sadk.Formats.Map;
using Sadk.Formats.Properties;
using Sadk.Viewer.Particles;
using N = System.Numerics;

namespace Sadk.Viewer.Map;

/// <summary>
/// The sparkles over ground resources (sadk-resurrected docs/sim/particles.md §3.14;
/// CLandscape::CollectResourceParticleCandidates S 0068b220, SpawnRandomResourceParticle S 0068ac10, the table of
/// CLandscape::ctor S 0068ad40). Now and then one random cell with a resource in a visible terrain block plays the
/// one-shot effect <c>Resource_&lt;good&gt;</c>.
/// <para>
/// The viewer has no fog of war, so every block counts as revealed and every cell as explored. The original walks
/// <c>CLandscape::visibleCells</c> in list order, drawing two numbers per block (x, then y) from the shared generator, so the
/// draw sequence and the candidate indices depend on that order. The list comes from <c>CTerrainCellMgr::CullCells</c>
/// S 006b6e20 → <c>GridQuadTree::Cull</c> S 006db440 (occlusion on while <c>planes[0x11] &gt; −0.2</c>, a cell budget) →
/// <c>CullNode</c> S 006db220: a depth-first walk; a node inside the frustum and not hidden by
/// <c>HorizonOcclusionBuffer::IsAabbOccluded</c> is collected whole (<c>CollectVisible</c>), a partly visible one recurses into
/// its four children in the order of the table at 007fc1b8 indexed by <c>(flags &gt;&gt; 1) &amp; 3</c> (set by
/// <c>SelectNearestChild</c>); horizon-occluded blocks are not in the list at all.
/// [TODO] S 006db220: that walk (with the horizon buffer, S 006dac90 family) is not ported; here the blocks in the view
/// frustum are taken nearest first, occluded ones included.
/// </para>
/// </summary>
public sealed class ResourceHints
{
    /// <summary>
    /// The static generator S 0088d47c, seeded once at program start with SetSeed(0x400) and used by nothing
    /// else, so the hints depend on everything the process showed before.
    /// </summary>
    static readonly ParticleRandom Random = new(0x400);

    readonly S2mMap m;
    readonly MapGeometry g;
    readonly ParticleView view;
    readonly int minTime, maxTime;
    readonly List<(int GoodId, string Effect)> table = new();
    readonly List<Block> blocks = new();
    readonly List<(int X, int Y, string Effect)> candidates = new();
    float nextCheck, particleTime;
    /// <summary>
    /// For the status line: hints started so far and the last one.
    /// </summary>
    public int Shown;
    public string Last = "";

    readonly record struct Block(int X0, int Y0, int X1, int Y1, bool AboveSea, Aabb Box);

    public ResourceHints(S2mMap map, MapGeometry geo, PropertyScripts props, ParticleView particles, int minTime, int maxTime)
    {
        m = map; g = geo; view = particles;
        this.minTime = minTime; this.maxTime = maxTime;
        // PropertiesDb::FindGoodIdByName S 00545f50 -> S 00545db0: the first good with exactly that name in the
        // good map's order (ascending signed id); several tribes' goods share each name, so only that one id counts
        foreach (var name in new[] { "IronOre", "Gold", "Coal", "Stone", "Gemstones" })
        {
            var id = props.Kinds.GetValueOrDefault("gp")?.Values.Where(r => r.Name == name).Select(r => r.Id)
                          .Order().Cast<int?>().FirstOrDefault();
            if (id is { } i) table.Add((i, "Resource_" + name));
        }
        // the terrain blocks: 4 x 4 cells with inclusive corners shared with the neighbours (TerrainCell x0..y1),
        // their highest vertex (UpdateHeightRange S 006b62b0) and world bounds
        for (int by = 0; by * 4 < m.Height; by++)
            for (int bx = 0; bx * 4 < m.Width; bx++)
            {
                int x0 = bx * 4, y0 = by * 4, x1 = Math.Min(x0 + 4, m.Width - 1), y1 = Math.Min(y0 + 4, m.Height - 1);
                int vx0 = 4 * x0 + 2 * (y0 & 1), vx1 = Math.Min(4 * x1 + 2 * (y1 & 1), m.VertexWidth - 1);
                int vy0 = 4 * y0, vy1 = Math.Min(4 * y1, m.VertexHeight - 1);
                int lo = int.MaxValue, hi = int.MinValue;
                for (int vy = vy0; vy <= vy1; vy++)
                    for (int vx = vx0; vx <= vx1; vx++) { int h = m.HeightAt(vx, vy); lo = Math.Min(lo, h); hi = Math.Max(hi, h); }
                float ylo = lo * g.HeightScale, yhi = Math.Max(hi * g.HeightScale, g.WaterY);
                var a = g.Vertex(vx0, vy0); var b = g.Vertex(vx1, vy1);
                var min = new Vector3(Math.Min(a.X, b.X) - g.StepX, ylo, Math.Min(a.Z, b.Z));
                var max = new Vector3(Math.Max(a.X, b.X) + g.StepX, yhi, Math.Max(a.Z, b.Z));
                // IsMaxHeightAtOrBelowSeaLevel S 006b4f70: the raw height against the renderer's sea level
                blocks.Add(new Block(x0, y0, x1, y1, hi > g.SeaLevel, new Aabb(min, max - min)));
            }
    }

    /// <summary>
    /// How many cells could ever show a hint (for the load report).
    /// The first cell that could show one, as a world position (Godot's axes), for checks.
    /// </summary>
    public Vector3? FirstCandidate()
    {
        for (int i = 0; i < m.GroundResources.Length; i++)
        {
            var r = m.GroundResources[i];
            if (r.Amount == 0 || r.Type == -1 || !table.Any(t => t.GoodId == r.Type)) continue;
            var (vx, vy) = S2mMap.CellVertex(i % m.Width, i / m.Width);
            return g.Vertex(vx, vy);
        }
        return null;
    }

    public int CandidateCells => m.GroundResources.Count(r => r.Amount != 0 && r.Type != -1 && table.Any(t => t.GoodId == r.Type));

    /// <summary>
    /// CMapRenderer::Update S 006888f0, every frame: the collection when it is due, then the spawn.
    /// </summary>
    public void Frame(Camera3D camera, float now)
    {
        if (now >= nextCheck && candidates.Count < 1) Collect(camera, now);
        if (candidates.Count == 0) return;
        int pick = Random.Range(0, candidates.Count - 1);
        if (pick >= 0 && pick < candidates.Count)
        {
            var (x, y, effect) = candidates[pick];
            var (vx, vy) = S2mMap.CellVertex(x, y);                     // TerrainGrid::CellToWorldPos S 00687790
            var p = g.Vertex(vx, vy);
            // a temporary Particles handle: StartByIndex(active, emitting, startTime = particleTime), then Stop(false),
            // which lets go of the effect (maxLoops 1) so that it deletes itself when its sparkles are done
            view.Start(effect, true, true, particleTime, new N.Vector3(p.X, p.Y, -p.Z), now)?.Stop(false);
            Shown++;
            Last = $"{effect} at cell ({x}, {y}), world {p.X:0.#}, {p.Z:0.#}, t = {now:0.##} s, next check {nextCheck:0.#} s";
            candidates.Clear();
        }
    }

    void Collect(Camera3D camera, float now)
    {
        particleTime = now;
        var planes = camera.GetFrustum();
        var eye = camera.GlobalPosition;
        foreach (var b in blocks.Where(b => ParticleView.InFrustum(planes, b.Box)).OrderBy(b => b.Box.GetCenter().DistanceSquaredTo(eye)))
        {
            if (!b.AboveSea) continue;
            int x = Random.Range(b.X0, b.X1), y = Random.Range(b.Y0, b.Y1);
            if (!m.InMap(x, y)) continue;
            var r = m.GroundResources[m.CellIndex(x, y)];
            if (r.Amount == 0 || r.Type == -1) continue;
            foreach (var (good, effect) in table)
                if (good == r.Type) { candidates.Add((x, y, effect)); break; }
        }
        nextCheck = candidates.Count > 0 ? Random.Range(minTime, maxTime) + now : Random.Range(minTime / 2, minTime) + now;
    }
}
