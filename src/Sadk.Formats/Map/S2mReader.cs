using System.Buffers.Binary;
using System.Text;
using Sadk.Formats.Container;

namespace Sadk.Formats.Map;

/// <summary>
/// Reads the map part of a decrypted .s2m payload strictly in order, with the version branches of the client's
/// loaders (GameFile_LoadMap S 005aa7b0 and the section loaders named in sadk-resurrected/docs/map-format.md;
/// a port of that document's reference parser, §8.1). Any byte it cannot account for is an error.
/// </summary>
public static partial class S2mReader
{
    /// <param name="path">the .s2m file</param>
    /// <param name="doodadHasLifetime">whether a doodad property id stores a lifetime int (its `lifeTime` is
    /// at least 0, `dd_setLifeTime`); the record size depends on it (§4.13).</param>
    public static S2mMap Load(string path, Func<int, bool> doodadHasLifetime) =>
        Parse(SadkContainer.ReadFile(path), doodadHasLifetime);

    /// <summary>
    /// Only the file header and MapInfo: name, size, players, the map's UUID; no property scripts needed.
    /// </summary>
    public static MapInfo ReadInfo(byte[] data)
    {
        var r = new R(data);
        r.Hdr("Game File Map", 0, 1);
        var info = new MapInfo();
        ReadMapInfo(r, info);
        return info;
    }

    public static S2mMap Parse(byte[] data, Func<int, bool> doodadHasLifetime)
    {
        var r = new R(data);
        var m = ParsePart(r, doodadHasLifetime);
        r.ExpectZeroTail();                                        // the writer's unused buffer capacity (§3.2)
        return m;
    }

    static S2mMap ParsePart(R r, Func<int, bool> doodadHasLifetime)
    {
        var m = new S2mMap { GameFileVersion = r.Hdr("Game File Map", 0, 1) };
        ReadMapInfo(r, m.Info);
        r.Hdr("LogicSystem", 8);                                   // NLogic::System::Load S 00527d60
        m.UidCounter = r.I64(); m.Running = r.B32(); m.FrameDelta = r.F32(); m.NextTickTime = r.F32(); m.AccumulatedTime = r.F32();
        m.TickCounter = r.U32();
        ReadMapSystem(r, m);
        ReadResources(r, m);
        ReadDoodads(r, m, doodadHasLifetime);
        r.Hdr("Logic Ambients", 0); r.B32();                       // NLogic::Ambients::Load S 00536fd0
        for (uint n = r.Count(24); n > 0; n--) m.Ambients.Add(new Ambient(r.I32(), r.Pc()));
        ReadNavy(r, m);
        if (m.GameFileVersion > 0)                                 // the spawn system only from version 1 on
        {
            r.Hdr("Logic SpawnSystem", 0); r.B32();                // LogicSpawnSystem::Load S 0052cf90
            for (uint n = r.Count(56); n > 0; n--)
            {
                int pid = r.I32(); r.Hdr("Logic Spawn", 0);
                m.Spawns.Add(new Spawn(pid, r.Uniq(), r.Pc()));
            }
        }
        return m;
    }

    static void ReadMapInfo(R r, MapInfo i)                        // MapInfo::Load S 0052bd40, v15
    {
        r.Hdr("MapInfo", 15);
        i.StartPositions.AddRange(r.PcVec());
        i.Name = r.Str();
        i.Width = r.I32(); i.Height = r.I32();
        for (int k = 0; k < 8; k++) i.PlayerController[k] = r.I32();
        for (int k = 0; k < 8; k++) i.Players[k] = (r.I32(), r.I32(), r.I32(), r.I32());
        i.WinCondition = r.I32(); i.WaterPreset = r.I32(); i.MapType = r.I32();
        r.Hdr("Core UUID", 0); i.GuidValid = r.B32(); i.Guid = r.Raw(16);
        i.NetworkGame = r.B32();
        for (int k = 0; k < 8; k++) i.PlayerNames[k] = r.Str();
        i.SaveGeneration = r.I32();
        i.ChestPositions.AddRange(r.PcVec());
        for (uint n = r.Count(8); n > 0; n--)
        {
            int tribe = r.I32(); var list = new List<(int, int)>();
            for (uint k = r.Count(8); k > 0; k--) list.Add((r.I32(), r.I32()));
            i.InitialGoods[tribe] = list;
        }
        for (uint n = r.Count(8); n > 0; n--)
        {
            int tribe = r.I32(); var list = new List<int>();
            for (uint k = r.Count(4); k > 0; k--) list.Add(r.I32());
            i.Sacrifices[tribe] = list;
        }
    }

    static void ReadMapSystem(R r, S2mMap m)                       // NMap::System::Load S 00672030
    {
        r.Hdr("MapSystem", 0); r.B32(); m.Width = r.I32(); m.Height = r.I32();
        if (m.Width <= 0 || m.Height <= 0 || m.Width > 4096 || m.Height > 4096) throw r.Fail($"map size {m.Width} x {m.Height}");
        r.Hdr("ElevationMap", 1); r.B32();
        m.MinHeight = r.I32(); m.VertexWidth = r.I32(); m.VertexHeight = r.I32();
        m.Heights = r.I32Array(checked(m.VertexWidth * m.VertexHeight));
        r.Hdr("PatternMap", 0); r.B32(); m.Patterns = r.I32Array((int)r.Count(4));
        r.Hdr("GridStatesMap", 0); r.B32();
        m.GridStates = Array.ConvertAll(r.I32Array((int)r.Count(4)), v => unchecked((uint)v));
        r.Hdr("Map Resources", 0); r.B32();
        int w = r.I32(), h = r.I32();
        m.GroundResources = new GroundResource[checked(w * h)];
        for (int k = 0; k < m.GroundResources.Length; k++) m.GroundResources[k] = new GroundResource(r.I32(), r.I32());
        r.Hdr("Map Territory", 0); r.B32(); w = r.I32(); h = r.I32(); m.Territory = r.I32Array(checked(w * h));
        r.Hdr("Map Exploration", 0, 1); r.B32(); w = r.I32(); h = r.I32();   // a byte flag widened to 4 bytes, per player
        for (int p = 0; p < 8; p++) m.Exploration[p] = Array.ConvertAll(r.I32Array(checked(w * h)), v => v != 0 ? (byte)1 : (byte)0);
        r.Hdr("Map Continents", 1); r.B32(); w = r.I32(); h = r.I32();   // Continents::Load S 006791b0
        m.Continent = r.I32Array(checked(w * h));
        for (uint n = r.Count(24); n > 0; n--)
        {
            int v = r.Hdr("Map Continent", 0, 1, 2, 3, 4);          // Continent::Load S 00677450
            uint count = r.U32(); bool water = r.B32(); int id = r.I32();
            (int, int, int, int)? rect = v > 0 ? (r.I32(), r.I32(), r.I32(), r.I32()) : null;
            if (v is 2 or 3) r.PcVec();                             // legacy cell list, discarded by the loader
            var nb = v > 2 ? r.I32Array((int)r.Count(4)) : Array.Empty<int>();
            m.Continents.Add(new ContinentInfo(id, water, count, rect, nb));
        }
        m.LandCellCount = r.U32();
    }

    static void ReadResources(R r, S2mMap m)                       // NResources::System::Load S 00540fd0
    {
        int v = m.ResourcesVersion = r.Hdr("resources", 4, 5, 6);
        r.B32();
        for (uint n = r.Count(108); n > 0; n--)
        {
            var d = new Deposit { PropertyId = r.I32() };
            int dv = r.Hdr("deposit", 0, 1);                        // Deposit::Load S 00542e80
            d.Id = r.Uniq(); d.Cell = r.Pc(); d.ReservingBuilding = r.Uniq(); d.FinePos = r.Ec(); d.Growth = r.F32();
            if (dv > 0) { d.DepletedTicks = r.I32(); d.TtlWithoutOwner = r.I32(); }
            m.Deposits.Add(d);
        }
        for (uint n = r.Count(200); n > 0; n--)
        {
            var a = new Animal { PropertyId = r.I32() };
            int av = r.Hdr("Resources Animal", 0, 1, 2, 3);         // Animal::Load S 00541d50
            a.Id = r.Uniq(); a.TimeStamp = r.F32(); a.Home = r.Pc();
            int mv = r.Hdr("Navy Movement", 0, 1);                  // NResources::Movement::Load S 00543750
            r.Hdr("Resources Path", 0);
            int pv = r.Hdr("Movement Path Base", 0, 1);             // PathBase::Load S 00772e40
            a.PathActive = r.B32();
            if (pv == 0 || a.PathActive) { a.Path.AddRange(r.PcVec()); a.PathValid = r.B32(); a.PathIndex = r.U32(); a.PathNew = r.B32(); }
            if (mv > 0) a.RegisteredCell = r.Pc();
            r.Hdr("Movement Base", 0);
            a.CurrentCell = r.Pc(); a.TargetCell = r.Pc(); a.NextCell = r.Pc();
            r.Hdr("Movement Interpolator", 0); a.InterpolatorProgress = r.F32(); a.InterpolatorA = r.F32(); a.InterpolatorB = r.F32();
            a.State = r.I32();
            if (av >= 1) a.Counter = r.I32();
            if (av >= 2) a.Hunter = r.Uniq();
            if (av >= 3) a.StackIndex = r.U32();
            m.Animals.Add(a);
        }
        if (v is 3 or 4) r.Skip(32);
        if (v > 3) { m.RoamTurn = r.I32(); m.RoamSearchesThisTick = r.I32(); }   // roam scheduling
        if (v > 5) m.MapTreeType = r.I32();
    }

    static void ReadDoodads(R r, S2mMap m, Func<int, bool> hasLifetime)   // NDoodads::System::Load S 00544ef0
    {
        r.Hdr("DoodadsSystem", 0); r.B32();
        for (int list = 0; list < 3; list++)
            for (uint n = r.Count(56); n > 0; n--)
            {
                var d = new Doodad { PropertyId = r.I32() };
                int ov = r.Hdr("DoodadsObject", 0, 1);              // Object::Load S 00545260
                d.Id = r.Uniq(); d.FinePos = r.Ec();
                if (ov == 0) { r.Pc(); d.Lifetime = r.I32(); }
                else if (hasLifetime(d.PropertyId)) d.Lifetime = r.I32();
                m.Doodads[list].Add(d);
            }
    }

    static void ReadNavy(R r, S2mMap m)                             // NNavy::System::Load S 005b4650
    {
        r.Hdr("Navy System", 3); r.B32();
        if (r.U32() != 0) throw r.Fail("ships in a map: the ship record is not part of the map grammar");
        r.Hdr("Navy ShipRoutes", 0); r.B32();
        for (uint n = r.Count(88); n > 0; n--)
        {
            int rv = r.Hdr("navy ShipRoute", 0, 1);                 // NavyShipRoute::Load S 005b7530
            var rt = new ShipRoute { Id = r.Uniq(), HarborA = r.Uniq(), HarborB = r.Uniq() };
            r.Hdr("Logic ReferncesShip", 0);
            if (r.U32() != 0) throw r.Fail("route ship references");
            if (rv > 0) { rt.Street = r.Uniq(); rt.Path.AddRange(r.PcVec()); }
            m.Routes.Add(rt);
        }
        r.Hdr("Navy Harbors", 0); r.B32();
        for (uint n = r.Count(64); n > 0; n--)
        {
            var h = new Harbor { PropertyId = r.U32() };
            int hv = r.Hdr("navy harbor", 0, 1, 2);                 // Harbor::Load S 005b59d0
            h.Id = r.Uniq(); h.Player = r.I32(); h.Cell = r.Pc();
            for (uint e = r.Count(56); e > 0; e--)
            {
                r.Hdr("Ship Route Position", 0);
                var ex = new HarborExit();
                for (uint k = r.Count(52); k > 0; k--) { r.Hdr("Navy Docking Position", 0); var ship = r.Uniq(); ex.Docks.Add((r.Pc(), ship)); }
                ex.Route = r.Uniq(); ex.Cell = r.Pc();
                h.Exits.Add(ex);
            }
            if (hv < 2) { r.Hdr("Logic ReferncesShip", 0); if (r.U32() != 0) throw r.Fail("harbor ship references"); }
            if (hv > 0) h.Flag = r.Uniq();
            m.Harbors.Add(h);
        }
    }

    sealed class R
    {
        readonly byte[] d; int p;
        public R(byte[] data) => d = data;

        public int Position => p;

        public InvalidDataException Fail(string what) => new($"@0x{p:x}: {what}");
        void Need(long n) { if (n < 0 || p + n > d.Length) throw Fail($"needs {n} bytes, {d.Length - p} left"); }
        public uint U32() { Need(4); var v = BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(p)); p += 4; return v; }
        public int I32() => unchecked((int)U32());
        public long I64() { Need(8); var v = BinaryPrimitives.ReadInt64LittleEndian(d.AsSpan(p)); p += 8; return v; }
        public float F32() => BitConverter.Int32BitsToSingle(I32());
        public bool B32() => U32() != 0;                            // ReadBool S 00780490
        public byte[] Raw(int n) { Need(n); var v = d.AsSpan(p, n).ToArray(); p += n; return v; }
        public void Skip(long n) { Need(n); p += (int)n; }
        public int[] I32Array(int n)
        {
            Need(4L * n);
            var a = new int[n];
            for (int i = 0; i < n; i++) a[i] = BinaryPrimitives.ReadInt32LittleEndian(d.AsSpan(p + 4 * i));
            p += 4 * n;
            return a;
        }
        public uint Count(int minRecord)
        {
            uint n = U32();
            if ((long)n * minRecord > d.Length - p) throw Fail($"count {n} cannot fit");
            return n;
        }
        public string Str()                                         // ReadString S 007808d0
        {
            uint n = U32();
            if (n >= 0x800) throw Fail($"string of {n} bytes");
            return Encoding.Latin1.GetString(Raw((int)n));
        }
        /// <summary>
        /// Section header {version, crc32(name), length(name)} (map-format.md §2.2).
        /// </summary>
        public int Hdr(string name, params int[] versions)
        {
            int at = p;
            int v = I32(); uint crc = U32(), len = U32();
            var bytes = Encoding.ASCII.GetBytes(name);
            if (crc != Crc32.Compute(bytes) || len != bytes.Length) { p = at; throw Fail($"expected section \"{name}\""); }
            if (Array.IndexOf(versions, v) < 0) { p = at; throw Fail($"\"{name}\" version {v} not supported"); }
            return v;
        }
        public Cell Pc() { Hdr("PatternCursor", 0); return new Cell(I32(), I32()); }
        public Cell Ec() { Hdr("ElevationCursor", 0); return new Cell(I32(), I32()); }
        public List<Cell> PcVec() { var l = new List<Cell>(); for (uint n = Count(20); n > 0; n--) l.Add(Pc()); return l; }
        /// <summary>
        /// NLogic::Unique: valid when the high dword is in [0, 0x7fffffff] (§2.3); null = none.
        /// </summary>
        public long? Uniq() { Hdr("logic UniqueId", 0); long v = I64(); return v < 0 ? null : v; }
        public void ExpectZeroTail()
        {
            for (int i = p; i < d.Length; i++) if (d[i] != 0) throw Fail($"{d.Length - p} bytes after the last section are not zero");
        }
    }
}
