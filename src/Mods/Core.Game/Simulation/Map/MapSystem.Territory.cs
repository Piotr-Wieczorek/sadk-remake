using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A territory source (<c>{x, y, player, radius}</c>, S 0067a260; map-resources.md §3.6): not stored, collected from the
/// buildings whenever needed.
/// </summary>
public readonly record struct TerritorySource(MapPos Cell, int Player, int Radius);

// Territory (NMap::Territory with ai::map::MapModifier, map-resources.md §3.6): the owner grid recomputed around a source
// that comes or goes, then the border bits, the construction flags, the announcement and the street and building checks
// around it.
public sealed partial class MapSystem
{
    readonly List<TerritorySource> sourceScratch = new();

    /// <summary>
    /// <c>MapModifier::AddTerritorySource(cell, radius, owner, notify)</c> S 00673af0 → <c>NMap::Territory::AddSource</c>
    /// S 0067a260 (read 2026-10-16): with a radius other than 0, the source list is the new source first, then the sources the
    /// village collects around it (<c>Territory_CollectSources</c> S 0067a030), and the owner of every in-map cell of the
    /// spiral of <c>radius</c> is recomputed (<see cref="RecalcArea"/>); then <see cref="OnTerritoryChangedAt"/>.
    /// </summary>
    public void AddTerritorySource(MapPos cell, int radius, int player, bool notify)
    {
        if (radius != 0)
        {
            sourceScratch.Clear();
            sourceScratch.Add(new TerritorySource(cell, player, radius));
            if (World.TryGetSystem<VillageSystem>(out var village)) village.CollectTerritorySources(cell, radius, sourceScratch);
            RecalcArea(cell, radius, sourceScratch, notify);
        }
        OnTerritoryChangedAt(cell, radius);
    }

    /// <summary>
    /// <c>MapModifier::RemoveTerritorySource</c> S 00673b20: the remaining sources collected (the collector leaves out the
    /// building anchored on <c>cell</c>), the same spiral recomputed without notification, then
    /// <see cref="OnTerritoryChangedAt"/>.
    /// </summary>
    public void RemoveTerritorySource(MapPos cell, int radius)
    {
        sourceScratch.Clear();
        if (World.TryGetSystem<VillageSystem>(out var village)) village.CollectTerritorySources(cell, radius, sourceScratch);
        RecalcArea(cell, radius, sourceScratch, false);
        OnTerritoryChangedAt(cell, radius);
    }

    /// <summary>
    /// <c>NMap::Territory::RecalcArea</c> S 00679960 (read 2026-10-16): every in-map cell of the spiral of <c>radius</c>, in
    /// spiral order, takes the owner <see cref="ComputeCellOwner"/> gives. A player who owned a cell that now has another owner
    /// is flagged; with <c>notify</c> the original posts <c>!Lost Territory.</c> to each flagged player (player messages are not
    /// built yet: the flags are not kept).
    /// </summary>
    void RecalcArea(MapPos center, int radius, List<TerritorySource> sources, bool notify)
    {
        _ = notify;
        foreach (var c in HexGrid.Spiral(center, radius))
            if (InMap(c)) territory[c.Y * Width + c.X] = ComputeCellOwner(c, sources);
    }

    /// <summary>
    /// <c>Territory_ComputeCellOwner</c> S 00679510 (read 2026-10-16): the first source in list order nearer than 3 owns the
    /// cell at once; otherwise each source whose (doubled below distance 5) radius reaches the cell offers
    /// <c>(float)r / (float)(d·d)</c> to its player, who keeps the largest offer; the owner is the player with the largest
    /// influence above 0, the lower index on a tie (strict comparison while scanning 0..7); −1 without one.
    /// </summary>
    public static int ComputeCellOwner(MapPos cell, IReadOnlyList<TerritorySource> sources)
    {
        Span<float> influence = stackalloc float[PlayerTable.SlotCount];
        foreach (var s in sources)
        {
            int d = HexGrid.Distance(s.Cell, cell);
            if (d < 3) return s.Player;
            int r = d < 5 ? s.Radius * 2 : s.Radius;
            float f = (float)r / (float)(d * d);
            if (d <= r && influence[s.Player] < f) influence[s.Player] = f;
        }
        int best = -1;
        float bestValue = 0f;
        for (int p = 0; p < PlayerTable.SlotCount; p++)
            if (bestValue < influence[p])
            {
                bestValue = influence[p];
                best = p;
            }
        return best;
    }

    /// <summary>
    /// <c>MapModifier::OnTerritoryChangedAt(cell, radius)</c> S 00673a50 (read 2026-10-16; its <c>bEnabled</c> byte is 1 during a
    /// match): the border bits of the half-open square <c>cell ± (radius + 2)</c>, the construction flags of the spiral of
    /// <c>radius + 4</c>, the territory announcement (the original's <c>TerritoryChanged</c> has no rectangle; here the square
    /// that holds every cell the change can touch), the foreign streets and the buildings outside territory within
    /// <c>radius + 4</c>.
    /// </summary>
    public void OnTerritoryChangedAt(MapPos cell, int radius)
    {
        int b = radius + 2;
        RefreshTerritoryBorderBits(cell.X - b, cell.Y - b, cell.X + b, cell.Y + b);
        World.MapBatch.InvalidateConstruction(cell, radius + 4, Width, Height);
        var rect = new GridRect(cell.X - b, cell.Y - b, cell.X + b - 1, cell.Y + b - 1).Clamp(Width, Height);
        if (!rect.IsEmpty) World.Emit(new MapChanged(MapLayer.Territory, rect));
        if (World.TryGetSystem<StreetNetSystem>(out var net)) net.RemoveForeignStreetsInRadius(cell, radius + 4);
        if (World.TryGetSystem<VillageSystem>(out var village)) village.MarkBuildingsOutsideTerritoryNear(cell, radius + 4);
    }

    /// <summary>
    /// <c>MapCellUpdater::RefreshTerritoryBorderBits(x0, y0, x1, y1)</c> S 0067b910: for every in-map cell of the half-open
    /// rectangle <c>x0 ≤ x &lt; x1</c>, <c>y0 ≤ y &lt; y1</c>, bit 0x20 is set when the cell is a border cell and cleared otherwise.
    /// </summary>
    public void RefreshTerritoryBorderBits(int x0, int y0, int x1, int y1)
    {
        for (int y = Math.Max(0, y0); y < Math.Min(y1, Height); y++)
            for (int x = Math.Max(0, x0); x < Math.Min(x1, Width); x++)
            {
                int i = y * Width + x;
                if (IsTerritoryBorderCell(new MapPos(x, y))) gridStates[i] |= GridBits.Border;
                else gridStates[i] &= ~GridBits.Border;
            }
    }

    /// <summary>
    /// <c>MapCellUpdater::IsTerritoryBorderCell</c> S 0067b5a0 (map-resources.md §3.3): the cell has an owner and one of its six
    /// neighbours lies outside the map or has another owner.
    /// </summary>
    public bool IsTerritoryBorderCell(MapPos cell)
    {
        int owner = territory[cell.Y * Width + cell.X];
        if (owner == -1) return false;
        for (int dir = 0; dir < 6; dir++)
        {
            var n = HexGrid.Step(cell, dir);
            if (!InMap(n) || territory[n.Y * Width + n.X] != owner) return true;
        }
        return false;
    }
}
