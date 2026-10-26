using Sadk.Formats.Binary;

namespace Sadk.Formats.Map;

/// <summary>
/// Writes the map part of a save or a map file (<c>GameFile_SaveMap</c> S 005a9fa0; sadk-resurrected/docs/map-format.md,
/// save-format.md §3.2) from a <see cref="S2mMap"/>, in the current versions of every section (save-format.md Appendix A),
/// so that <see cref="S2mReader"/> reads back exactly what was written. The "initialised" bools the reader discards are
/// written as 1, the value every shipped map stores. Maps are written in ascending key order (the original's
/// <c>std::map</c>); the map's UUID is written as stored, where the original's <c>MapInfo::Store</c> S 00529db0 writes a fresh
/// one for a map whose UUID is not valid (a remake save stays a function of the state).
/// </summary>
public static class S2mWriter
{
    /// <summary>
    /// The map part's bytes (no container, no padding).
    /// </summary>
    public static byte[] Write(S2mMap m)
    {
        var w = new TaggedWriter();
        Write(w, m);
        return w.ToArray();
    }

    /// <summary>
    /// Appends the map part to <paramref name="into"/>.
    /// </summary>
    public static void Write(Stream into, S2mMap m)
    {
        var bytes = Write(m);
        into.Write(bytes);
    }

    static void Write(TaggedWriter w, S2mMap m)
    {
        w.Section("Game File Map", 1);
        WriteMapInfo(w, m.Info);
        w.Section("LogicSystem", 8);                                   // NLogic::System::Save S 005275c0
        w.Int64(m.UidCounter); w.Bool(m.Running); w.Single(m.FrameDelta); w.Single(m.NextTickTime); w.Single(m.AccumulatedTime);
        w.UInt32(m.TickCounter);
        WriteMapSystem(w, m);
        WriteResources(w, m);
        w.Section("DoodadsSystem", 0); w.Bool(true);                     // NDoodads::System::Store S 00543bf0
        foreach (var list in m.Doodads)
        {
            w.Count(list.Count);
            foreach (var d in list)
            {
                w.Int32(d.PropertyId);
                w.Section("DoodadsObject", 1);
                w.Uniq(d.Id); w.ElevationCursor(d.FinePos);
                if (d.Lifetime is { } life) w.Int32(life);
            }
        }
        w.Section("Logic Ambients", 0); w.Bool(true);                    // NLogic::Ambients::Store S 00536600
        w.Count(m.Ambients.Count);
        foreach (var a in m.Ambients) { w.Int32(a.Type); w.PatternCursor(a.Cell); }
        WriteNavy(w, m);
        w.Section("Logic SpawnSystem", 0); w.Bool(true);                 // LogicSpawnSystem::Save S 0052cb70
        w.Count(m.Spawns.Count);
        foreach (var s in m.Spawns)
        {
            w.Int32(s.PropertyId);
            w.Section("Logic Spawn", 0);
            w.Uniq(s.Id); w.PatternCursor(s.Cell);
        }
    }

    static void WriteMapInfo(TaggedWriter w, MapInfo i)                        // NLogic::MapInfo::Store S 00529db0, v15
    {
        w.Section("MapInfo", 15);
        w.PatternCursors(i.StartPositions);
        w.String(i.Name);
        w.Int32(i.Width); w.Int32(i.Height);
        for (int k = 0; k < 8; k++) w.Int32(i.PlayerController[k]);
        for (int k = 0; k < 8; k++) { var p = i.Players[k]; w.Int32(p.Tribe); w.Int32(p.Colour); w.Int32(p.Team); w.Int32(p.Ai); }
        w.Int32(i.WinCondition); w.Int32(i.WaterPreset); w.Int32(i.MapType);
        w.Section("Core UUID", 0); w.Bool(i.GuidValid);                  // NCore::UUID::Serialize S 0057ce20
        if (i.Guid.Length != 16) throw new InvalidDataException($"a map UUID of {i.Guid.Length} bytes");
        w.Bytes(i.Guid);
        w.Bool(i.NetworkGame);
        for (int k = 0; k < 8; k++) w.String(i.PlayerNames[k]);
        w.Int32(i.SaveGeneration);
        w.PatternCursors(i.ChestPositions);
        w.Count(i.InitialGoods.Count);
        foreach (var (tribe, list) in i.InitialGoods.OrderBy(e => e.Key))
        {
            w.Int32(tribe);
            w.Count(list.Count);
            foreach (var (good, amount) in list) { w.Int32(good); w.Int32(amount); }
        }
        w.Count(i.Sacrifices.Count);
        foreach (var (tribe, list) in i.Sacrifices.OrderBy(e => e.Key))
        {
            w.Int32(tribe);
            w.Count(list.Count);
            foreach (var s in list) w.Int32(s);
        }
    }

    static void WriteMapSystem(TaggedWriter w, S2mMap m)                       // NMap::System::Store S 00671930
    {
        int cells = checked(m.Width * m.Height);
        w.Section("MapSystem", 0); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        w.Section("ElevationMap", 1); w.Bool(true);
        w.Int32(m.MinHeight); w.Int32(m.VertexWidth); w.Int32(m.VertexHeight);
        if (m.Heights.Length != m.VertexWidth * m.VertexHeight) throw new InvalidDataException("the height grid does not match its size");
        w.Int32s(m.Heights);
        w.Section("PatternMap", 0); w.Bool(true); w.Count(m.Patterns.Length); w.Int32s(m.Patterns);
        w.Section("GridStatesMap", 0); w.Bool(true); w.Count(m.GridStates.Length);
        foreach (var g in m.GridStates) w.UInt32(g);
        w.Section("Map Resources", 0); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        Same(m.GroundResources.Length, cells, "ground resource");
        foreach (var g in m.GroundResources) { w.Int32(g.Amount); w.Int32(g.Type); }
        w.Section("Map Territory", 0); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        Same(m.Territory.Length, cells, "territory");
        w.Int32s(m.Territory);
        w.Section("Map Exploration", 1); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);
        for (int p = 0; p < 8; p++)
        {
            Same(m.Exploration[p].Length, cells, "exploration");
            foreach (var e in m.Exploration[p]) w.Int32(e != 0 ? 1 : 0);
        }
        w.Section("Map Continents", 1); w.Bool(true); w.Int32(m.Width); w.Int32(m.Height);   // Continents::Store
        Same(m.Continent.Length, cells, "continent");
        w.Int32s(m.Continent);
        w.Count(m.Continents.Count);
        foreach (var c in m.Continents)
        {
            w.Section("Map Continent", 4);
            w.UInt32(c.CellCount); w.Bool(c.IsWater); w.Int32(c.Id);
            var (x0, y0, x1, y1) = c.Rect ?? (0, 0, 0, 0);
            w.Int32(x0); w.Int32(y0); w.Int32(x1); w.Int32(y1);
            w.Count(c.Neighbours.Length); w.Int32s(c.Neighbours);
        }
        w.UInt32(m.LandCellCount);
    }

    static void Same(int length, int cells, string what)
    {
        if (length != cells) throw new InvalidDataException($"the {what} grid has {length} cells, the map {cells}");
    }

    static void WriteResources(TaggedWriter w, S2mMap m)                       // NResources::System::Store S 0053e960, v6
    {
        w.Section("resources", 6); w.Bool(true);
        w.Count(m.Deposits.Count);
        foreach (var d in m.Deposits)
        {
            w.Int32(d.PropertyId);
            w.Section("deposit", 1);
            w.Uniq(d.Id); w.PatternCursor(d.Cell); w.Uniq(d.ReservingBuilding); w.ElevationCursor(d.FinePos); w.Single(d.Growth);
            w.Int32(d.DepletedTicks); w.Int32(d.TtlWithoutOwner);
        }
        w.Count(m.Animals.Count);
        foreach (var a in m.Animals)
        {
            w.Int32(a.PropertyId);
            w.Section("Resources Animal", 3);
            w.Uniq(a.Id); w.Single(a.TimeStamp); w.PatternCursor(a.Home);
            w.Section("Navy Movement", a.RegisteredCell is null ? 0 : 1);
            w.Section("Resources Path", 0);
            w.Section("Movement Path Base", 1);
            w.Bool(a.PathActive);
            if (a.PathActive) { w.PatternCursors(a.Path); w.Bool(a.PathValid); w.UInt32(a.PathIndex); w.Bool(a.PathNew); }
            if (a.RegisteredCell is { } reg) w.PatternCursor(reg);
            w.Section("Movement Base", 0);
            w.PatternCursor(a.CurrentCell); w.PatternCursor(a.TargetCell); w.PatternCursor(a.NextCell);
            w.Section("Movement Interpolator", 0); w.Single(a.InterpolatorProgress); w.Single(a.InterpolatorA); w.Single(a.InterpolatorB);
            w.Int32(a.State); w.Int32(a.Counter); w.Uniq(a.Hunter); w.UInt32(a.StackIndex);
        }
        w.Int32(m.RoamTurn); w.Int32(m.RoamSearchesThisTick);
        w.Int32(m.MapTreeType);
    }

    static void WriteNavy(TaggedWriter w, S2mMap m)                            // NNavy::System::Store S 005b35d0
    {
        w.Section("Navy System", 3); w.Bool(true);
        w.UInt32(0);                                                   // ships: the remake's map record has none
        w.Section("Navy ShipRoutes", 0); w.Bool(true);
        w.Count(m.Routes.Count);
        foreach (var rt in m.Routes)
        {
            w.Section("navy ShipRoute", 1);
            w.Uniq(rt.Id); w.Uniq(rt.HarborA); w.Uniq(rt.HarborB);
            w.Section("Logic ReferncesShip", 0); w.UInt32(0);
            w.Uniq(rt.Street); w.PatternCursors(rt.Path);
        }
        w.Section("Navy Harbors", 0); w.Bool(true);
        w.Count(m.Harbors.Count);
        foreach (var h in m.Harbors)
        {
            w.UInt32(h.PropertyId);
            w.Section("navy harbor", 2);
            w.Uniq(h.Id); w.Int32(h.Player); w.PatternCursor(h.Cell);
            w.Count(h.Exits.Count);
            foreach (var e in h.Exits)
            {
                w.Section("Ship Route Position", 0);
                w.Count(e.Docks.Count);
                foreach (var (cell, ship) in e.Docks) { w.Section("Navy Docking Position", 0); w.Uniq(ship); w.PatternCursor(cell); }
                w.Uniq(e.Route); w.PatternCursor(e.Cell);
            }
            w.Uniq(h.Flag);
        }
    }

    /// <summary>
    /// A unique id of the map record: null is none (-1).
    /// </summary>
    static void Uniq(this TaggedWriter w, long? id) => w.UniqueId(id ?? -1);
}
