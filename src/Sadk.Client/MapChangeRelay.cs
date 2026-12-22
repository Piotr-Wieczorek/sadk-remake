using Sadk.Engine.Simulation;

namespace Core.Game.Rendering;

/// <summary>
/// Brings the simulation's map changes to the renderer during a match (docs/remake/sim-boundary.md §5, renderer.md §10.1):
/// each <see cref="MapChanged"/> of a published tick record (<see cref="Note"/>) copies the changed part of the world's grids
/// into the shown map at once (heights with the surface, <see cref="MapData.HeightsChanged"/>; territory, patterns and the
/// grid bits of those cells; the viewing player's explored cells, <see cref="MapData.ViewingPlayer"/>, whose changes alone are
/// relayed), so the entity events of the same records already see the new ground; the layers hear of the frame's changes
/// once, after every record (<see cref="Flush"/>), with overlapping rectangles of a layer merged. The world's build is not
/// relayed: the shown map was copied after it.
/// <para>
/// In a match the grids it reads are the read model's grid mirror (<see cref="Sadk.Engine.Simulation.ReadModel.GridMirror"/>,
/// what the shown world's map is once the host mirrors the grids, sim-boundary.md §4.4): the host applies the records' grid
/// patches to it as the main thread takes them, so the relay never reads the live map; the grid states, which no
/// <see cref="MapChanged"/> announces, follow their patches (<see cref="NotePatches"/>). The map editor's still world has no
/// host: there the relay reads the live map.
/// </para>
/// <para>
/// The original announces every change to its scene at once (<c>NMap::CallbackReceiver</c>, rendering.md §3.2: slot 0 the
/// height rectangle S 0067ef80 / S 006882e0, slot 1 patterns, 2 re-initialised, 3 territory without a rectangle, 4
/// exploration); the remake gathers them per frame, since several ticks may run in one.
/// </para>
/// </summary>
public sealed class MapChangeRelay
{
    readonly MapRenderer renderer;
    readonly IMapView world;
    readonly List<MapChange> pending = new();

    /// <param name="renderer">the renderer that shows the world's map</param>
    /// <param name="world">the world's map as the presentation reads it (the grid mirror in a match), read when a change is noted</param>
    public MapChangeRelay(MapRenderer renderer, IMapView world)
    {
        this.renderer = renderer;
        this.world = world;
    }

    /// <summary>
    /// The changes noted since the last <see cref="Flush"/>.
    /// </summary>
    public IReadOnlyList<MapChange> Pending => pending;

    /// <summary>
    /// Takes one map change of a published record: the shown map takes the world's values over its rectangle now.
    /// </summary>
    public void Note(MapChanged e)
    {
        if (renderer.Map is not { } shown) return;
        var m = shown.Map;
        if (world.Width != m.Width || world.Height != m.Height || world.VertexWidth != m.VertexWidth) return;
        var layer = e.Layer;
        if (layer == MapLayer.Heights)
        {
            var r = e.Rect.Clamp(m.VertexWidth, m.VertexHeight);
            if (r.IsEmpty) return;
            var src = world.Heights;
            for (int vy = r.Y0; vy <= r.Y1; vy++)
                src.Slice(vy * m.VertexWidth + r.X0, r.Width).CopyTo(m.Heights.AsSpan(vy * m.VertexWidth + r.X0, r.Width));
            // the cells whose sample vertices lie in the rectangle: their water and shore bits follow the heights
            CopyCells(new GridRect((r.X0 - 2) / 4, r.Y0 / 4, (r.X1 + 3) / 4, (r.Y1 + 3) / 4), states: true);
            var (x0, y0, x1, y1) = shown.HeightsChanged(r.X0, r.Y0, r.X1, r.Y1);
            Add(new MapChange(layer, new GridRect(x0, y0, x1, y1), e.Player));
            return;
        }
        if (layer == MapLayer.Exploration)
        {
            // only the viewing player's (or every player's, -1): the fog of war shows that one (renderer.md §4.5; the
            // original's CMapRenderer::OnVisibilityRegionChanged S 00688d40 compares the player with the local one), and
            // those of the players the map's exploration source follows, relayed as the viewer's
            int viewer = shown.ViewingPlayer;
            if (viewer < 0) return;
            var source = renderer.Services.Get<FogOfWar.IExplorationSource>();
            var r = e.Rect.Clamp(m.Width, m.Height);
            if (r.IsEmpty) return;
            bool any = false;
            for (int p = 0; p < m.Exploration.Length; p++)
            {
                if (!Copies(p, e.Player, viewer, source)) continue;
                CopyExploration(r, p);
                any = true;
            }
            if (any) Add(new MapChange(layer, r, viewer));
            return;
        }
        if (layer == MapLayer.Reinitialised)
        {
            world.Heights.CopyTo(m.Heights);
            CopyCells(GridRect.All(m.Width, m.Height), states: true, patterns: true, territory: true);
            var source = renderer.Services.Get<FogOfWar.IExplorationSource>();
            for (int p = 0; p < m.Exploration.Length; p++)
                if (shown.ViewingPlayer >= 0 && Copies(p, -1, shown.ViewingPlayer, source)) CopyExploration(GridRect.All(m.Width, m.Height), p);
            var (x0, y0, x1, y1) = shown.HeightsChanged(0, 0, m.VertexWidth - 1, m.VertexHeight - 1);
            Add(new MapChange(MapLayer.Heights, new GridRect(x0, y0, x1, y1)));
            Add(new MapChange(layer, GridRect.All(m.Width, m.Height), e.Player));
            return;
        }
        if (layer == MapLayer.Territory) CopyCells(e.Rect, states: true, territory: true);
        else if (layer == MapLayer.Patterns) CopyCells(e.Rect, states: true, patterns: true);
        Add(e.Rect.IsEmpty ? default : new MapChange(layer, e.Rect.Clamp(m.Width, m.Height), e.Player));
    }

    /// <summary>
    /// A record's grid patches (sim-boundary.md §4.4): the cells of the grid-state patches into the shown map (their writers
    /// announce no change; the other layers come with their <see cref="MapChanged"/>, <see cref="Note"/>).
    /// </summary>
    public void NotePatches(ReadOnlySpan<Sadk.Engine.Simulation.ReadModel.GridPatch> patches)
    {
        if (renderer.Map is not { } shown) return;
        var m = shown.Map;
        if (world.Width != m.Width || world.Height != m.Height) return;
        foreach (var p in patches)
            if (p.Layer == MapLayer.GridStates) CopyCells(p.Rect, states: true);
    }

    /// <summary>
    /// Hands the noted changes to the layers (<see cref="MapRenderer.ApplyMapChanges"/>) and forgets them.
    /// </summary>
    public void Flush()
    {
        if (pending.Count == 0) return;
        var changes = pending.ToArray();
        pending.Clear();
        renderer.ApplyMapChanges(changes);
    }

    // a change joins one of its layer's and player's rectangles that it overlaps or touches, else it is added
    void Add(MapChange c)
    {
        if (c.Layer.Name is null || c.Rect.IsEmpty) return;
        for (int i = 0; i < pending.Count; i++)
        {
            var p = pending[i];
            if (p.Layer != c.Layer || p.Player != c.Player || !Touches(p.Rect, c.Rect)) continue;
            pending[i] = p with { Rect = p.Rect.Union(c.Rect) };
            return;
        }
        pending.Add(c);
    }

    static bool Touches(GridRect a, GridRect b) => a.X0 <= b.X1 + 1 && b.X0 <= a.X1 + 1 && a.Y0 <= b.Y1 + 1 && b.Y0 <= a.Y1 + 1;

    /// <summary>
    /// Whether an exploration change of <paramref name="changed"/> (−1 every player's) copies <paramref name="player"/>'s
    /// cells into the shown map: the viewing player's always, another's when the map's exploration source follows it
    /// (<see cref="FogOfWar.IExplorationSource.Follows"/>).
    /// </summary>
    public static bool Copies(int player, int changed, int viewer, FogOfWar.IExplorationSource? source) =>
        (changed == player || changed == -1) && (player == viewer || source?.Follows(player) == true);

    // a player's explored cells of a rectangle (clamped) into the shown map; the whole plane when the shown map holds none of
    // the player's yet (a player the exploration source starts to follow)
    void CopyExploration(GridRect r, int player)
    {
        var m = renderer.Map!.Map;
        if (player >= m.Exploration.Length) return;
        int cells = m.Width * m.Height;
        if (m.Exploration[player].Length != cells)
        {
            m.Exploration[player] = new byte[cells];
            r = GridRect.All(m.Width, m.Height);
        }
        var grid = m.Exploration[player];
        for (int y = r.Y0; y <= r.Y1; y++)
            for (int x = r.X0; x <= r.X1; x++)
                grid[y * m.Width + x] = world.IsExplored(new MapPos(x, y), player) ? (byte)1 : (byte)0;
    }

    void CopyCells(GridRect rect, bool states = false, bool patterns = false, bool territory = false)
    {
        var m = renderer.Map!.Map;
        var r = rect.Clamp(m.Width, m.Height);
        if (r.IsEmpty) return;
        for (int y = r.Y0; y <= r.Y1; y++)
        {
            int at = y * m.Width + r.X0;
            if (states && m.GridStates.Length == world.GridStates.Length) world.GridStates.Slice(at, r.Width).CopyTo(m.GridStates.AsSpan(at, r.Width));
            if (patterns && m.Patterns.Length == world.Patterns.Length) world.Patterns.Slice(at, r.Width).CopyTo(m.Patterns.AsSpan(at, r.Width));
            if (territory && m.Territory.Length == world.Territory.Length) world.Territory.Slice(at, r.Width).CopyTo(m.Territory.AsSpan(at, r.Width));
        }
    }
}
