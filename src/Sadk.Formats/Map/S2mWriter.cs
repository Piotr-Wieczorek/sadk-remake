using System.Buffers.Binary;
using System.Text;
using Sadk.Formats.Container;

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
        var w = new W();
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

    static void Write(W w, S2mMap m)
    {
        w.Hdr("Game File Map", 1);
        WriteMapInfo(w, m.Info);
        w.Hdr("LogicSystem", 8);                                   // NLogic::System::Save S 005275c0
        w.I64(m.UidCounter); w.B32(m.Running); w.F32(m.FrameDelta); w.F32(m.NextTickTime); w.F32(m.AccumulatedTime);
        w.U32(m.TickCounter);
        WriteMapSystem(w, m);
        WriteResources(w, m);
        w.Hdr("DoodadsSystem", 0); w.B32(true);                     // NDoodads::System::Store S 00543bf0
        foreach (var list in m.Doodads)
        {
            w.Count(list.Count);
            foreach (var d in list)
            {
                w.I32(d.PropertyId);
                w.Hdr("DoodadsObject", 1);
                w.Uniq(d.Id); w.Ec(d.FinePos);
                if (d.Lifetime is { } life) w.I32(life);
            }
        }
        w.Hdr("Logic Ambients", 0); w.B32(true);                    // NLogic::Ambients::Store S 00536600
        w.Count(m.Ambients.Count);
        foreach (var a in m.Ambients) { w.I32(a.Type); w.Pc(a.Cell); }
        WriteNavy(w, m);
        w.Hdr("Logic SpawnSystem", 0); w.B32(true);                 // LogicSpawnSystem::Save S 0052cb70
        w.Count(m.Spawns.Count);
        foreach (var s in m.Spawns)
        {
            w.I32(s.PropertyId);
            w.Hdr("Logic Spawn", 0);
            w.Uniq(s.Id); w.Pc(s.Cell);
        }
    }

    static void WriteMapInfo(W w, MapInfo i)                        // NLogic::MapInfo::Store S 00529db0, v15
    {
        w.Hdr("MapInfo", 15);
        w.PcVec(i.StartPositions);
        w.Str(i.Name);
        w.I32(i.Width); w.I32(i.Height);
        for (int k = 0; k < 8; k++) w.I32(i.PlayerController[k]);
        for (int k = 0; k < 8; k++) { var p = i.Players[k]; w.I32(p.Tribe); w.I32(p.Colour); w.I32(p.Team); w.I32(p.Ai); }
        w.I32(i.WinCondition); w.I32(i.WaterPreset); w.I32(i.MapType);
        w.Hdr("Core UUID", 0); w.B32(i.GuidValid);                  // NCore::UUID::Serialize S 0057ce20
        if (i.Guid.Length != 16) throw new InvalidDataException($"a map UUID of {i.Guid.Length} bytes");
        w.Raw(i.Guid);
        w.B32(i.NetworkGame);
        for (int k = 0; k < 8; k++) w.Str(i.PlayerNames[k] ?? "");
        w.I32(i.SaveGeneration);
        w.PcVec(i.ChestPositions);
        w.Count(i.InitialGoods.Count);
        foreach (var (tribe, list) in i.InitialGoods.OrderBy(e => e.Key))
        {
            w.I32(tribe);
            w.Count(list.Count);
            foreach (var (good, amount) in list) { w.I32(good); w.I32(amount); }
        }
        w.Count(i.Sacrifices.Count);
        foreach (var (tribe, list) in i.Sacrifices.OrderBy(e => e.Key))
        {
            w.I32(tribe);
            w.Count(list.Count);
            foreach (var s in list) w.I32(s);
        }
    }

    static void WriteMapSystem(W w, S2mMap m)                       // NMap::System::Store S 00671930
    {
        int cells = checked(m.Width * m.Height);
        w.Hdr("MapSystem", 0); w.B32(true); w.I32(m.Width); w.I32(m.Height);
        w.Hdr("ElevationMap", 1); w.B32(true);
        w.I32(m.MinHeight); w.I32(m.VertexWidth); w.I32(m.VertexHeight);
        if (m.Heights.Length != m.VertexWidth * m.VertexHeight) throw new InvalidDataException("the height grid does not match its size");
        w.I32s(m.Heights);
        w.Hdr("PatternMap", 0); w.B32(true); w.Count(m.Patterns.Length); w.I32s(m.Patterns);
        w.Hdr("GridStatesMap", 0); w.B32(true); w.Count(m.GridStates.Length);
        foreach (var g in m.GridStates) w.U32(g);
        w.Hdr("Map Resources", 0); w.B32(true); w.I32(m.Width); w.I32(m.Height);
        Same(m.GroundResources.Length, cells, "ground resource");
        foreach (var g in m.GroundResources) { w.I32(g.Amount); w.I32(g.Type); }
        w.Hdr("Map Territory", 0); w.B32(true); w.I32(m.Width); w.I32(m.Height);
        Same(m.Territory.Length, cells, "territory");
        w.I32s(m.Territory);
        w.Hdr("Map Exploration", 1); w.B32(true); w.I32(m.Width); w.I32(m.Height);
        for (int p = 0; p < 8; p++)
        {
            Same(m.Exploration[p].Length, cells, "exploration");
            foreach (var e in m.Exploration[p]) w.I32(e != 0 ? 1 : 0);
        }
        w.Hdr("Map Continents", 1); w.B32(true); w.I32(m.Width); w.I32(m.Height);   // Continents::Store
        Same(m.Continent.Length, cells, "continent");
        w.I32s(m.Continent);
        w.Count(m.Continents.Count);
        foreach (var c in m.Continents)
        {
            w.Hdr("Map Continent", 4);
            w.U32(c.CellCount); w.B32(c.IsWater); w.I32(c.Id);
            var (x0, y0, x1, y1) = c.Rect ?? (0, 0, 0, 0);
            w.I32(x0); w.I32(y0); w.I32(x1); w.I32(y1);
            w.Count(c.Neighbours.Length); w.I32s(c.Neighbours);
        }
        w.U32(m.LandCellCount);
    }

    static void Same(int length, int cells, string what)
    {
        if (length != cells) throw new InvalidDataException($"the {what} grid has {length} cells, the map {cells}");
    }

    static void WriteResources(W w, S2mMap m)                       // NResources::System::Store S 0053e960, v6
    {
        w.Hdr("resources", 6); w.B32(true);
        w.Count(m.Deposits.Count);
        foreach (var d in m.Deposits)
        {
            w.I32(d.PropertyId);
            w.Hdr("deposit", 1);
            w.Uniq(d.Id); w.Pc(d.Cell); w.Uniq(d.ReservingBuilding); w.Ec(d.FinePos); w.F32(d.Growth);
            w.I32(d.DepletedTicks); w.I32(d.TtlWithoutOwner);
        }
        w.Count(m.Animals.Count);
        foreach (var a in m.Animals)
        {
            w.I32(a.PropertyId);
            w.Hdr("Resources Animal", 3);
            w.Uniq(a.Id); w.F32(a.TimeStamp); w.Pc(a.Home);
            w.Hdr("Navy Movement", a.RegisteredCell is null ? 0 : 1);
            w.Hdr("Resources Path", 0);
            w.Hdr("Movement Path Base", 1);
            w.B32(a.PathActive);
            if (a.PathActive) { w.PcVec(a.Path); w.B32(a.PathValid); w.U32(a.PathIndex); w.B32(a.PathNew); }
            if (a.RegisteredCell is { } reg) w.Pc(reg);
            w.Hdr("Movement Base", 0);
            w.Pc(a.CurrentCell); w.Pc(a.TargetCell); w.Pc(a.NextCell);
            w.Hdr("Movement Interpolator", 0); w.F32(a.InterpolatorProgress); w.F32(a.InterpolatorA); w.F32(a.InterpolatorB);
            w.I32(a.State); w.I32(a.Counter); w.Uniq(a.Hunter); w.U32(a.StackIndex);
        }
        w.I32(m.RoamTurn); w.I32(m.RoamSearchesThisTick);
        w.I32(m.MapTreeType);
    }

    static void WriteNavy(W w, S2mMap m)                            // NNavy::System::Store S 005b35d0
    {
        w.Hdr("Navy System", 3); w.B32(true);
        w.U32(0);                                                   // ships: the remake's map record has none
        w.Hdr("Navy ShipRoutes", 0); w.B32(true);
        w.Count(m.Routes.Count);
        foreach (var rt in m.Routes)
        {
            w.Hdr("navy ShipRoute", 1);
            w.Uniq(rt.Id); w.Uniq(rt.HarborA); w.Uniq(rt.HarborB);
            w.Hdr("Logic ReferncesShip", 0); w.U32(0);
            w.Uniq(rt.Street); w.PcVec(rt.Path);
        }
        w.Hdr("Navy Harbors", 0); w.B32(true);
        w.Count(m.Harbors.Count);
        foreach (var h in m.Harbors)
        {
            w.U32(h.PropertyId);
            w.Hdr("navy harbor", 2);
            w.Uniq(h.Id); w.I32(h.Player); w.Pc(h.Cell);
            w.Count(h.Exits.Count);
            foreach (var e in h.Exits)
            {
                w.Hdr("Ship Route Position", 0);
                w.Count(e.Docks.Count);
                foreach (var (cell, ship) in e.Docks) { w.Hdr("Navy Docking Position", 0); w.Uniq(ship); w.Pc(cell); }
                w.Uniq(e.Route); w.Pc(e.Cell);
            }
            w.Uniq(h.Flag);
        }
    }

    sealed class W
    {
        byte[] d = new byte[0x10000];
        int p;

        public byte[] ToArray() => d.AsSpan(0, p).ToArray();

        Span<byte> Grow(int n)
        {
            if (p + n > d.Length) Array.Resize(ref d, Math.Max(d.Length * 2, p + n));
            var s = d.AsSpan(p, n);
            p += n;
            return s;
        }

        public void U32(uint v) => BinaryPrimitives.WriteUInt32LittleEndian(Grow(4), v);
        public void I32(int v) => BinaryPrimitives.WriteInt32LittleEndian(Grow(4), v);
        public void I64(long v) => BinaryPrimitives.WriteInt64LittleEndian(Grow(8), v);
        public void F32(float v) => U32(BitConverter.SingleToUInt32Bits(v));
        public void B32(bool v) => U32(v ? 1u : 0u);
        public void Raw(ReadOnlySpan<byte> v) => v.CopyTo(Grow(v.Length));
        public void Count(int n) => U32(checked((uint)n));

        public void I32s(int[] values)
        {
            var s = Grow(4 * values.Length);
            for (int i = 0; i < values.Length; i++) BinaryPrimitives.WriteInt32LittleEndian(s[(4 * i)..], values[i]);
        }

        public void Str(string s)                                   // WriteString S 00780580
        {
            if (s.Length >= 0x800) throw new InvalidDataException($"a string of {s.Length} characters");
            U32((uint)s.Length);
            var span = Grow(s.Length);
            for (int i = 0; i < s.Length; i++) span[i] = s[i] <= 'ÿ' ? (byte)s[i] : (byte)'?';
        }

        public void Hdr(string name, int version)                   // BeginWriteSection S 0057cfc0
        {
            var bytes = Encoding.ASCII.GetBytes(name);
            I32(version); U32(Crc32.Compute(bytes)); U32((uint)bytes.Length);
        }

        public void Pc(Cell c) { Hdr("PatternCursor", 0); I32(c.X); I32(c.Y); }
        public void Ec(Cell c) { Hdr("ElevationCursor", 0); I32(c.X); I32(c.Y); }
        public void PcVec(IReadOnlyCollection<Cell> cells) { Count(cells.Count); foreach (var c in cells) Pc(c); }
        public void Uniq(long? id) { Hdr("logic UniqueId", 0); I64(id ?? -1); }
    }
}
