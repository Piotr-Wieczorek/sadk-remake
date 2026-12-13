using Sadk.Formats.Binary;
using Sadk.Formats.Map;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A map written in the layout of a DnG map (docs/remake/map-editor.md §6.5, map-format.md §9), for the import's tests while no
/// DnG map is at hand: the sections and versions the S2-modders' description of DnG's format names (<c>s2-map-format</c>, read,
/// none of its code taken) and AdK's loaders read (the <c>S2mReader</c> branches): no <c>Game File Map</c> tag, the map info of
/// version 9 (or older), the logic system of version 7 with its triggers, the map's grids as AdK's, the resources of version 4
/// (deposits of version 1, animals of version 2, the 32 bytes of the animals' respawn), the doodads of version 1, the ambient
/// sounds, and nothing after them but zeros. [inferred] as the description is; the first real DnG map confirms it.
/// </summary>
static class DngTestMaps
{
    /// <summary>
    /// The map's plain bytes in DnG's layout, its map info of <paramref name="mapInfoVersion"/> (7 to 9).
    /// </summary>
    public static byte[] Write(S2mMap m, int mapInfoVersion = 9, Func<int, bool>? hasLifetime = null)
    {
        var w = new TaggedWriter();
        WriteMapInfo(w, m.Info, mapInfoVersion);
        w.Section("LogicSystem", 7);
        w.Int64(m.UidCounter); w.Bool(m.Running); w.Single(m.FrameDelta); w.Single(m.NextTickTime); w.Single(m.AccumulatedTime);
        w.Section("TriggerSystem", 0); w.Bool(true);
        w.Count(m.Triggers.Count);
        foreach (var t in m.Triggers)
        {
            w.Section("TriggerObject", 1); w.Bool(true);
            w.UniqueId(t.Id ?? -1); w.Int32(t.Type); w.PatternCursor(t.Cell); w.Int32(t.Value); w.Bool(t.Active); w.String(t.Name);
            w.Int32(t.Owner); w.Single(t.Time);
        }
        w.UInt32(m.TickCounter);
        WriteMapSystem(w, m);
        WriteResources(w, m);
        w.Section("DoodadsSystem", 0); w.Bool(true);
        foreach (var list in m.Doodads)
        {
            w.Count(list.Count);
            foreach (var d in list)
            {
                w.Int32(d.PropertyId);
                w.Section("DoodadsObject", 1);
                w.UniqueId(d.Id ?? -1); w.ElevationCursor(d.FinePos);
                if (hasLifetime?.Invoke(d.PropertyId) ?? d.Lifetime is not null) w.Int32(d.Lifetime ?? 0);
            }
        }
        w.Section("Logic Ambients", 0); w.Bool(true);
        w.Count(m.Ambients.Count);
        foreach (var a in m.Ambients) { w.Int32(a.Type); w.PatternCursor(a.Cell); }
        w.Bytes(new byte[64]);                                          // the writer's buffer after the last section
        return w.ToArray();
    }

    static void WriteMapInfo(TaggedWriter w, MapInfo i, int v)
    {
        w.Section("MapInfo", v);
        w.PatternCursors(i.StartPositions);
        w.String(i.Name);
        w.Int32(i.Width); w.Int32(i.Height);
        for (int k = 0; k < 8; k++) w.Int32(i.PlayerController[k]);
        for (int k = 0; k < 8; k++) { var p = i.Players[k]; w.Int32(p.Tribe); w.Int32(p.Colour); w.Int32(p.Team); w.Int32(p.Ai); }
        w.Int32(i.WinCondition); w.Int32(i.WaterPreset); w.Int32(i.MapType);
        w.Section("Core UUID", 0); w.Bool(i.GuidValid); w.Bytes(i.Guid);
        if (v >= 8)
        {
            w.Bool(i.NetworkGame);
            for (int k = 0; k < 8; k++) w.String(i.PlayerNames[k]);
        }
        if (v >= 9) w.Int32(i.SaveGeneration);
    }

    static void WriteMapSystem(TaggedWriter w, S2mMap m)
    {
        w.Section("MapSystem", 0); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        w.Section("ElevationMap", 1); w.Bool(true);
        w.Int32(m.MinHeight); w.Int32(m.VertexWidth); w.Int32(m.VertexHeight); w.Int32s(m.Heights);
        w.Section("PatternMap", 0); w.Bool(true); w.Count(m.Patterns.Length); w.Int32s(m.Patterns);
        w.Section("GridStatesMap", 0); w.Bool(true); w.Count(m.GridStates.Length);
        foreach (var g in m.GridStates) w.UInt32(g);
        w.Section("Map Resources", 0); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        foreach (var g in m.GroundResources) { w.Int32(g.Amount); w.Int32(g.Type); }
        w.Section("Map Territory", 0); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height); w.Int32s(m.Territory);
        w.Section("Map Exploration", 1); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        for (int p = 0; p < 8; p++) foreach (var e in m.Exploration[p]) w.Int32(e);
        w.Section("Map Continents", 1); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        w.Int32s(m.Continent);
        w.Count(m.Continents.Count);
        foreach (var c in m.Continents)
        {
            w.Section("Map Continent", 3);
            w.UInt32(c.CellCount); w.Bool(c.IsWater); w.Int32(c.Id);
            var (x0, y0, x1, y1) = c.Rect ?? (0, 0, 0, 0);
            w.Int32(x0); w.Int32(y0); w.Int32(x1); w.Int32(y1);
            w.Count(0);                                                 // the cell list version 3 still writes
            w.Count(c.Neighbours.Length); w.Int32s(c.Neighbours);
        }
        w.UInt32(m.LandCellCount);
    }

    static void WriteResources(TaggedWriter w, S2mMap m)
    {
        w.Section("resources", 4); w.Bool(true);
        w.Count(m.Deposits.Count);
        foreach (var d in m.Deposits)
        {
            w.Int32(d.PropertyId);
            w.Section("deposit", 1);
            w.UniqueId(d.Id ?? -1); w.PatternCursor(d.Cell); w.UniqueId(d.ReservingBuilding ?? -1); w.ElevationCursor(d.FinePos);
            w.Single(d.Growth); w.Int32(d.DepletedTicks); w.Int32(d.TtlWithoutOwner);
        }
        w.Count(m.Animals.Count);
        foreach (var a in m.Animals)
        {
            w.Int32(a.PropertyId);
            w.Section("Resources Animal", 2);
            w.UniqueId(a.Id ?? -1); w.Single(a.TimeStamp); w.PatternCursor(a.Home);
            w.Section("Navy Movement", a.RegisteredCell is null ? 0 : 1);
            w.Section("Resources Path", 0);
            w.Section("Movement Path Base", 1);
            w.Bool(a.PathActive);
            if (a.PathActive) { w.PatternCursors(a.Path); w.Bool(a.PathValid); w.UInt32(a.PathIndex); w.Bool(a.PathNew); }
            if (a.RegisteredCell is { } reg) w.PatternCursor(reg);
            w.Section("Movement Base", 0);
            w.PatternCursor(a.CurrentCell); w.PatternCursor(a.TargetCell); w.PatternCursor(a.NextCell);
            w.Section("Movement Interpolator", 0); w.Single(a.InterpolatorProgress); w.Single(a.InterpolatorA); w.Single(a.InterpolatorB);
            w.Int32(a.State); w.Int32(a.Counter); w.UniqueId(a.Hunter ?? -1);
        }
        w.Bytes(new byte[32]);                                          // the animals' respawn, which AdK's loader skips
        w.Int32(m.RoamTurn); w.Int32(m.RoamSearchesThisTick);
    }
}
