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
    /// heights, patterns, grid states, ground resources, territory, exploration, continents. Not saved, as in the original:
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
        for (int p = 0; p < PlayerTable.SlotCount; p++) m.Exploration[p] = exploration[p].ToArray();
        m.Continent = continents.ToArray();
        m.Continents.Clear();
        m.Continents.AddRange(continentList);
        m.LandCellCount = landCells;
    }

    /// <summary>
    /// The stored grids and the map info in canonical form (the net tick checksum leaves the map out).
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
        foreach (var e in exploration) w.Bytes(e);
        w.Int32s(continents);
        w.Int32(continentList.Count);
        w.UInt32(landCells);
        Info.WriteState(w);
    }
}
