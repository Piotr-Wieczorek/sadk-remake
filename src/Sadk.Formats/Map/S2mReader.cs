using Sadk.Formats.Binary;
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
        var r = new TaggedReader(data);
        r.Section("Game File Map", 0, 1);
        var info = new MapInfo();
        ReadMapInfo(r, info);
        return info;
    }

    public static S2mMap Parse(byte[] data, Func<int, bool> doodadHasLifetime)
    {
        var r = new TaggedReader(data);
        var m = ParsePart(r, doodadHasLifetime);
        r.ExpectZeroTail();                                        // the writer's unused buffer capacity (§3.2)
        return m;
    }

    static S2mMap ParsePart(TaggedReader r, Func<int, bool> doodadHasLifetime)
    {
        var m = new S2mMap { GameFileVersion = r.Section("Game File Map", 0, 1) };
        ReadMapInfo(r, m.Info);
        r.Section("LogicSystem", 8);                                   // NLogic::System::Load S 00527d60
        m.UidCounter = r.Int64(); m.Running = r.Bool(); m.FrameDelta = r.Single(); m.NextTickTime = r.Single(); m.AccumulatedTime = r.Single();
        m.TickCounter = r.UInt32();
        ReadMapSystem(r, m);
        ReadResources(r, m);
        ReadDoodads(r, m, doodadHasLifetime);
        r.Section("Logic Ambients", 0); r.Bool();                       // NLogic::Ambients::Load S 00536fd0
        for (int n = r.Count(24); n > 0; n--) m.Ambients.Add(new Ambient(r.Int32(), r.PatternCursor()));
        ReadNavy(r, m);
        if (m.GameFileVersion > 0)                                 // the spawn system only from version 1 on
        {
            r.Section("Logic SpawnSystem", 0); r.Bool();                // LogicSpawnSystem::Load S 0052cf90
            for (int n = r.Count(56); n > 0; n--)
            {
                int pid = r.Int32(); r.Section("Logic Spawn", 0);
                m.Spawns.Add(new Spawn(pid, r.Uniq(), r.PatternCursor()));
            }
        }
        return m;
    }

    static void ReadMapInfo(TaggedReader r, MapInfo i)                        // MapInfo::Load S 0052bd40, v15
    {
        r.Section("MapInfo", 15);
        i.StartPositions.AddRange(r.PatternCursors());
        i.Name = r.String();
        i.Width = r.Int32(); i.Height = r.Int32();
        for (int k = 0; k < 8; k++) i.PlayerController[k] = r.Int32();
        for (int k = 0; k < 8; k++) i.Players[k] = (r.Int32(), r.Int32(), r.Int32(), r.Int32());
        i.WinCondition = r.Int32(); i.WaterPreset = r.Int32(); i.MapType = r.Int32();
        r.Section("Core UUID", 0); i.GuidValid = r.Bool(); i.Guid = r.Bytes(16);
        i.NetworkGame = r.Bool();
        for (int k = 0; k < 8; k++) i.PlayerNames[k] = r.String();
        i.SaveGeneration = r.Int32();
        i.ChestPositions.AddRange(r.PatternCursors());
        for (int n = r.Count(8); n > 0; n--)
        {
            int tribe = r.Int32(); var list = new List<(int, int)>();
            for (int k = r.Count(8); k > 0; k--) list.Add((r.Int32(), r.Int32()));
            i.InitialGoods[tribe] = list;
        }
        for (int n = r.Count(8); n > 0; n--)
        {
            int tribe = r.Int32(); var list = new List<int>();
            for (int k = r.Count(4); k > 0; k--) list.Add(r.Int32());
            i.Sacrifices[tribe] = list;
        }
    }

    static void ReadMapSystem(TaggedReader r, S2mMap m)                       // NMap::System::Load S 00672030
    {
        r.Section("MapSystem", 0); r.Bool(); m.Width = r.Int32(); m.Height = r.Int32();
        if (m.Width <= 0 || m.Height <= 0 || m.Width > 4096 || m.Height > 4096) throw r.Fail($"map size {m.Width} x {m.Height}");
        r.Section("ElevationMap", 1); r.Bool();
        m.MinHeight = r.Int32(); m.VertexWidth = r.Int32(); m.VertexHeight = r.Int32();
        m.Heights = r.Int32s(checked(m.VertexWidth * m.VertexHeight));
        r.Section("PatternMap", 0); r.Bool(); m.Patterns = r.Int32s(r.Count(4));
        r.Section("GridStatesMap", 0); r.Bool();
        m.GridStates = Array.ConvertAll(r.Int32s(r.Count(4)), v => unchecked((uint)v));
        r.Section("Map Resources", 0); r.Bool();
        int w = r.Int32(), h = r.Int32();
        m.GroundResources = new GroundResource[checked(w * h)];
        for (int k = 0; k < m.GroundResources.Length; k++) m.GroundResources[k] = new GroundResource(r.Int32(), r.Int32());
        r.Section("Map Territory", 0); r.Bool(); w = r.Int32(); h = r.Int32(); m.Territory = r.Int32s(checked(w * h));
        r.Section("Map Exploration", 0, 1); r.Bool(); w = r.Int32(); h = r.Int32();   // a byte flag widened to 4 bytes, per player
        for (int p = 0; p < 8; p++) m.Exploration[p] = Array.ConvertAll(r.Int32s(checked(w * h)), v => v != 0 ? (byte)1 : (byte)0);
        r.Section("Map Continents", 1); r.Bool(); w = r.Int32(); h = r.Int32();   // Continents::Load S 006791b0
        m.Continent = r.Int32s(checked(w * h));
        for (int n = r.Count(24); n > 0; n--)
        {
            int v = r.Section("Map Continent", 0, 1, 2, 3, 4);          // Continent::Load S 00677450
            uint count = r.UInt32(); bool water = r.Bool(); int id = r.Int32();
            (int, int, int, int)? rect = v > 0 ? (r.Int32(), r.Int32(), r.Int32(), r.Int32()) : null;
            if (v is 2 or 3) r.PatternCursors();                             // legacy cell list, discarded by the loader
            var nb = v > 2 ? r.Int32s(r.Count(4)) : Array.Empty<int>();
            m.Continents.Add(new ContinentInfo(id, water, count, rect, nb));
        }
        m.LandCellCount = r.UInt32();
    }

    static void ReadResources(TaggedReader r, S2mMap m)                       // NResources::System::Load S 00540fd0
    {
        int v = m.ResourcesVersion = r.Section("resources", 4, 5, 6);
        r.Bool();
        for (int n = r.Count(108); n > 0; n--)
        {
            var d = new Deposit { PropertyId = r.Int32() };
            int dv = r.Section("deposit", 0, 1);                        // Deposit::Load S 00542e80
            d.Id = r.Uniq(); d.Cell = r.PatternCursor(); d.ReservingBuilding = r.Uniq(); d.FinePos = r.ElevationCursor(); d.Growth = r.Single();
            if (dv > 0) { d.DepletedTicks = r.Int32(); d.TtlWithoutOwner = r.Int32(); }
            m.Deposits.Add(d);
        }
        for (int n = r.Count(200); n > 0; n--)
        {
            var a = new Animal { PropertyId = r.Int32() };
            int av = r.Section("Resources Animal", 0, 1, 2, 3);         // Animal::Load S 00541d50
            a.Id = r.Uniq(); a.TimeStamp = r.Single(); a.Home = r.PatternCursor();
            int mv = r.Section("Navy Movement", 0, 1);                  // NResources::Movement::Load S 00543750
            r.Section("Resources Path", 0);
            int pv = r.Section("Movement Path Base", 0, 1);             // PathBase::Load S 00772e40
            a.PathActive = r.Bool();
            if (pv == 0 || a.PathActive) { a.Path.AddRange(r.PatternCursors()); a.PathValid = r.Bool(); a.PathIndex = r.UInt32(); a.PathNew = r.Bool(); }
            if (mv > 0) a.RegisteredCell = r.PatternCursor();
            r.Section("Movement Base", 0);
            a.CurrentCell = r.PatternCursor(); a.TargetCell = r.PatternCursor(); a.NextCell = r.PatternCursor();
            r.Section("Movement Interpolator", 0); a.InterpolatorProgress = r.Single(); a.InterpolatorA = r.Single(); a.InterpolatorB = r.Single();
            a.State = r.Int32();
            if (av >= 1) a.Counter = r.Int32();
            if (av >= 2) a.Hunter = r.Uniq();
            if (av >= 3) a.StackIndex = r.UInt32();
            m.Animals.Add(a);
        }
        if (v is 3 or 4) r.Skip(32);
        if (v > 3) { m.RoamTurn = r.Int32(); m.RoamSearchesThisTick = r.Int32(); }   // roam scheduling
        if (v > 5) m.MapTreeType = r.Int32();
    }

    static void ReadDoodads(TaggedReader r, S2mMap m, Func<int, bool> hasLifetime)   // NDoodads::System::Load S 00544ef0
    {
        r.Section("DoodadsSystem", 0); r.Bool();
        for (int list = 0; list < 3; list++)
            for (int n = r.Count(56); n > 0; n--)
            {
                var d = new Doodad { PropertyId = r.Int32() };
                int ov = r.Section("DoodadsObject", 0, 1);              // Object::Load S 00545260
                d.Id = r.Uniq(); d.FinePos = r.ElevationCursor();
                if (ov == 0) { r.PatternCursor(); d.Lifetime = r.Int32(); }
                else if (hasLifetime(d.PropertyId)) d.Lifetime = r.Int32();
                m.Doodads[list].Add(d);
            }
    }

    static void ReadNavy(TaggedReader r, S2mMap m)                             // NNavy::System::Load S 005b4650
    {
        r.Section("Navy System", 3); r.Bool();
        if (r.UInt32() != 0) throw r.Fail("ships in a map: the ship record is not part of the map grammar");
        r.Section("Navy ShipRoutes", 0); r.Bool();
        for (int n = r.Count(88); n > 0; n--)
        {
            int rv = r.Section("navy ShipRoute", 0, 1);                 // NavyShipRoute::Load S 005b7530
            var rt = new ShipRoute { Id = r.Uniq(), HarborA = r.Uniq(), HarborB = r.Uniq() };
            r.Section("Logic ReferncesShip", 0);
            if (r.UInt32() != 0) throw r.Fail("route ship references");
            if (rv > 0) { rt.Street = r.Uniq(); rt.Path.AddRange(r.PatternCursors()); }
            m.Routes.Add(rt);
        }
        r.Section("Navy Harbors", 0); r.Bool();
        for (int n = r.Count(64); n > 0; n--)
        {
            var h = new Harbor { PropertyId = r.UInt32() };
            int hv = r.Section("navy harbor", 0, 1, 2);                 // Harbor::Load S 005b59d0
            h.Id = r.Uniq(); h.Player = r.Int32(); h.Cell = r.PatternCursor();
            for (int e = r.Count(56); e > 0; e--)
            {
                r.Section("Ship Route Position", 0);
                var ex = new HarborExit();
                for (int k = r.Count(52); k > 0; k--) { r.Section("Navy Docking Position", 0); var ship = r.Uniq(); ex.Docks.Add((r.PatternCursor(), ship)); }
                ex.Route = r.Uniq(); ex.Cell = r.PatternCursor();
                h.Exits.Add(ex);
            }
            if (hv < 2) { r.Section("Logic ReferncesShip", 0); if (r.UInt32() != 0) throw r.Fail("harbor ship references"); }
            if (hv > 0) h.Flag = r.Uniq();
            m.Harbors.Add(h);
        }
    }

    /// <summary>
    /// <c>NLogic::Unique</c>: valid when the high dword is in [0, 0x7fffffff] (map-format.md §2.3); null = none.
    /// </summary>
    static long? Uniq(this TaggedReader r)
    {
        long v = r.UniqueId();
        return v < 0 ? null : v;
    }

    /// <summary>
    /// The writer's unused buffer capacity after the last section (§3.2): zero bytes only.
    /// </summary>
    static void ExpectZeroTail(this TaggedReader r)
    {
        var rest = r.Peek(r.Remaining);
        if (rest.IndexOfAnyExcept((byte)0) >= 0) throw r.Fail($"{rest.Length} bytes after the last section are not zero");
    }
}
