using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

/// <remarks>
/// <para>
/// The continent partition (<c>NMap::Continents</c>, map-resources.md §2.3, map-format.md §4.11 and §5.6): a map carries it and
/// a load takes it as stored; <see cref="RebuildContinents"/> computes it anew from the grid-state bits and the patterns.
/// </para>
/// </remarks>
public sealed partial class MapSystem
{
    /// <summary>
    /// <c>MapModifier::RebuildContinents</c> S 00672d80 → <c>NMap::Continents::Rebuild</c> S 00679430 [known]: every cell's continent
    /// set to −1 and the continent list emptied, then <c>RecomputeAll</c> S 00679120 (row by row, y outer and x inner, every cell
    /// still at −1 seeds a flood fill with the next id, which counts only when the seed was accepted, so the ids are dense and
    /// equal the index in the list) and <c>RecountLandCells</c> S 00678010 (<see cref="LandCellCount"/>: the cells of the land
    /// continents). The map scripts' blocking doodads call it (<c>logic.map_createDoodad</c>, <c>logic.map_removeDoodads</c>), and
    /// a map-update batch that was asked for it (<see cref="MapUpdateBatch.RequestContinentRebuild"/>, S 00532120) at its close.
    /// <para>
    /// The street net's index of map continents (<c>NetContinentIds</c>) and the computer players' continent ids keep what they
    /// were built with; the original refreshes the computer players separately (<c>NAI::System::RefreshPlayersAndResourceMap</c>
    /// S 00581960) and never the street net's index.
    /// </para>
    /// <para>
    /// Announced as <see cref="MapChanged"/> on <see cref="MapLayer.Continents"/> over the whole map (a remake addition: the
    /// original notifies nobody; its debug overlay reads the grid every frame).
    /// </para>
    /// <para>
    /// In the map editor's world the chests of the map (<see cref="Chests.MapChests"/>) do not cut their cell out of its continent:
    /// the map part holds none of them.
    /// </para>
    /// </summary>
    public void RebuildContinents()
    {
        if (IsSetUp && World.TryGetSystem<Chests.ChestSystem>(out var chests))
        {
            var cells = chests.ClearMarks(gridStates, this);
            PartitionContinents();
            foreach (int i in cells) gridStates[i] |= GridBits.LogicObject;
            statesDirty.Mark(All);
        }
        else PartitionContinents();
        World.Emit(new MapChanged(MapLayer.Continents, All));
    }

    void PartitionContinents()
    {
        Array.Fill(continents, -1);
        continentList.Clear();
        var blocked = new Dictionary<int, bool>();
        int next = 0;
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                if (continents[y * Width + x] == -1 && FloodFillContinent(new MapPos(x, y), next, blocked)) next++;
        landCells = 0;
        foreach (var c in continentList)
            if (!c.IsWater) landCells += c.CellCount;
    }

    /// <summary>
    /// <c>NMap::Continents::FloodFillContinent</c> S 00678d70 [known]: a cell joins a continent when it lacks the logic-object bit
    /// (0x400) and its water bit (0x4) equals the continent's kind; a land cell must in addition lack the cliff bit (0x40) and
    /// stand on a pattern that is not blocked (pattern property +0x3c). The seed decides the kind (water continents are separate
    /// from land ones) and is refused when it fails the test. A depth-first walk with a stack popped from the back visits the
    /// neighbours of each cell in the order the original steps to them: direction 4, then from there 0, 1, 2, 3, 4 (one hex
    /// ring); an unassigned neighbour that passes joins and is pushed, an assigned one of another continent is recorded as a
    /// neighbour (<c>Continent::AddNeighbour</c> S 00677420: once, in the order met). <c>Continent::AddCell</c> S 00676fd0 counts
    /// the cell and widens the bounds (<c>MapRect::ExpandToPoint</c>). The finished continent is appended to the list.
    /// </summary>
    bool FloodFillContinent(MapPos seed, int id, Dictionary<int, bool> blocked)
    {
        uint seedFlags = gridStates[seed.Y * Width + seed.X];
        if ((seedFlags & GridBits.LogicObject) != 0) return false;
        bool water = (seedFlags & GridBits.Water) != 0;
        if (!water && (PatternBlocked(patterns[seed.Y * Width + seed.X], blocked) || (seedFlags & GridBits.Cliff) != 0)) return false;

        uint count = 0;
        int x0 = 0, y0 = 0, x1 = 0, y1 = 0;
        var neighbours = new List<int>();
        void AddCell(MapPos c)
        {
            continents[c.Y * Width + c.X] = id;
            if (count == 0) (x0, y0, x1, y1) = (c.X, c.Y, c.X, c.Y);
            else (x0, y0, x1, y1) = (Math.Min(x0, c.X), Math.Min(y0, c.Y), Math.Max(x1, c.X), Math.Max(y1, c.Y));
            count++;
        }

        var stack = new List<MapPos> { seed };
        AddCell(seed);
        while (stack.Count != 0)
        {
            var nb = stack[^1];
            stack.RemoveAt(stack.Count - 1);
            nb = HexGrid.Step(nb, 4);
            for (int dir = 0; dir < 6; dir++)
            {
                if (InMap(nb))
                {
                    int i = nb.Y * Width + nb.X, other = continents[i];
                    if (other == -1)
                    {
                        uint flags = gridStates[i];
                        if ((flags & GridBits.LogicObject) == 0 && water == ((flags & GridBits.Water) != 0)
                            && (water || !PatternBlocked(patterns[i], blocked) && (flags & GridBits.Cliff) == 0))
                        {
                            AddCell(nb);
                            stack.Add(nb);
                        }
                    }
                    else if (other != id && !neighbours.Contains(other)) neighbours.Add(other);
                }
                nb = HexGrid.Step(nb, dir);
            }
        }
        continentList.Add(new ContinentInfo(id, water, count, (x0, y0, x1, y1), neighbours.ToArray()));
        return true;
    }

    /// <summary>
    /// The pattern property's <c>blocked</c> (+0x3c, <c>pa_setBlocked</c>; <c>GetPatternProperty</c> S 005475a0), looked up once
    /// per pattern id and rebuild. [deviation: crash] S 005475a0: the original's lookup has no not-found case (the checked
    /// iterator aborts on a pattern id the properties lack); here such a pattern counts as not blocked.
    /// </summary>
    bool PatternBlocked(int pattern, Dictionary<int, bool> cache)
    {
        if (cache.TryGetValue(pattern, out bool b)) return b;
        b = World.Registry is { } r && r.TryGetById(BaseKinds.Pattern, pattern, out var e) && e.Definition is PatternDef { Blocked: true };
        cache[pattern] = b;
        return b;
    }

    /// <summary>
    /// The close of a map-update batch that was asked for a rebuild (<c>MapUpdateBatch_End</c> S 005321c0), or the request with no
    /// batch open (S 00532120).
    /// </summary>
    void IMapBatchHandler.FlushContinents(MapBatchFlush flush)
    {
        if (flush.RebuildContinents) RebuildContinents();
    }
}
