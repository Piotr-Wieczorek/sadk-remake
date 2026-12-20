using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

public sealed partial class MapSystem : IMapPartSource
{
    /// <summary>
    /// The map part's sections this system writes.
    /// </summary>
    public IReadOnlyList<string> MapSections => new[] { MapPartSections.Info, MapPartSections.Map };

    /// <summary>
    /// The map info and the seven grids of a save's map part (<c>NMap::System::Store</c> S 00671930; map-resources.md §7):
    /// heights, patterns, grid states, ground resources, territory, exploration (the planes held, an empty plane for a slot
    /// without one; at least the original's eight slots), continents. Not saved, as in the original:
    /// the construction flags (recomputed for the whole map by <see cref="WorldBuildPhase.InitAfterMapLoad"/>) and the object
    /// layers (each object's post-load registers itself).
    /// </summary>
    public void ExportMap(S2mMap m)
    {
        Info.Export(m.Info);
        m.Width = Width;
        m.Height = Height;
        m.MinHeight = WaterLevel;
        m.VertexWidth = VertexWidth;
        m.VertexHeight = VertexHeight;
        m.Heights = heights.ToArray();
        m.Patterns = patterns.ToArray();
        m.GridStates = gridStates.ToArray();
        m.GroundResources = resources.Select(r => new GroundResource(r.Amount, r.Type)).ToArray();
        m.Territory = territory.ToArray();
        m.Exploration = new byte[Math.Max(PlayerTable.SlotCount, exploration.Length)][];
        for (int p = 0; p < m.Exploration.Length; p++) m.Exploration[p] = p < exploration.Length && exploration[p] is { } plane ? plane.ToArray() : [];
        m.Continent = continents.ToArray();
        m.Continents.Clear();
        m.Continents.AddRange(continentList);
        m.LandCellCount = landCells;
    }

    /// <summary>
    /// The stored grids and the map info in canonical form (the net tick checksum leaves the map out); of the exploration the
    /// planes held, each after its slot.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Int32(Width);
        w.Int32(Height);
        w.Int32(WaterLevel);
        w.Int32s(heights);
        w.Int32s(patterns);
        w.UInt32s(gridStates);
        foreach (var r in resources) { w.Int32(r.Amount); w.Int32(r.Type); }
        w.Int32s(territory);
        for (int p = 0; p < exploration.Length; p++)
            if (exploration[p] is { } e)
            {
                w.Int32(p);
                w.Bytes(e);
            }
        w.Int32s(continents);
        w.Int32(continentList.Count);
        w.UInt32(landCells);
        Info.WriteState(w);
    }

    /// <summary>
    /// The lockstep checks the map in a piece per 65,536 cells (docs/remake/multiplayer.md §6): its grids are the largest state of
    /// a match (on a 1024 x 1024 map 26 ms to hash whole on a capped processor, too much for one net tick).
    /// </summary>
    public override int StatePieces => PiecesByMapArea(CellsPerPiece);

    const int CellsPerPiece = 1 << 16;

    /// <summary>
    /// A share of every grid (<see cref="SimSystem.PieceRange"/>) after the map's size; piece 0 with the continents' count, the
    /// land cells and the map info: together what <see cref="WriteState"/> writes.
    /// </summary>
    public override void WriteStatePiece(int piece, int pieces, ChecksumWriter w)
    {
        w.Int32(Width);
        w.Int32(Height);
        w.Int32(WaterLevel);
        w.Int32s(heights.AsSpan()[PieceRange(heights.Length, piece, pieces)]);
        w.Int32s(patterns.AsSpan()[PieceRange(patterns.Length, piece, pieces)]);
        w.UInt32s(gridStates.AsSpan()[PieceRange(gridStates.Length, piece, pieces)]);
        foreach (var r in resources.AsSpan()[PieceRange(resources.Length, piece, pieces)]) { w.Int32(r.Amount); w.Int32(r.Type); }
        w.Int32s(territory.AsSpan()[PieceRange(territory.Length, piece, pieces)]);
        for (int p = 0; p < exploration.Length; p++)
            if (exploration[p] is { } e)
            {
                w.Int32(p);
                w.Bytes(e.AsSpan()[PieceRange(e.Length, piece, pieces)]);
            }
        w.Int32s(continents.AsSpan()[PieceRange(continents.Length, piece, pieces)]);
        if (piece != 0) return;
        w.Int32(continentList.Count);
        w.UInt32(landCells);
        Info.WriteState(w);
    }
}
