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
        ReadLogic(r, m);
        ReadMapSystem(r, m);
        ReadResources(r, m);
        ReadDoodads(r, m, doodadHasLifetime);
        ReadAmbients(r, m);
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

    /// <summary>
    /// <c>NLogic::MapInfo::Load</c> S 0052bd40 with its version gates (read 2026-12-13): the start positions and the name; from
    /// version 2 the size; the eight slot kinds; from 3 per slot tribe, colour and team, from 6 its computer level; from 1 the win
    /// condition, from 4 the water preset, from 5 the map type; from 7 the UUID (an older map gets none here: the original makes a
    /// new one, <c>NCore::UUID::Generate</c> S 0057ce00, which is the caller's to do); from 8 the network flag and the eight names;
    /// from 9 the save-generation marker (0 before); from 10 the chest positions, the starting goods and the sacrifices. A field a
    /// version lacks keeps the value <see cref="MapInfo"/> starts with. The version read is <see cref="MapInfo.Version"/>; the
    /// load's upgrades of an older one (version 13 and before <c>ResetInitialGoodsFromTribes</c> S 0052b550, 12 and before
    /// <c>ResetSacrificesFromTribes</c> S 0052bb40, 14 and before <c>NormalizeInitialGoodsForTribes</c> S 0052a670) need the
    /// tribes of the registry and are the caller's (the map editor's DnG import, <c>Core.MapEditor.Import.MapInfoUpgrades</c>).
    /// </summary>
    internal static void ReadMapInfo(TaggedReader r, MapInfo i)
    {
        int v = i.Version = r.Section("MapInfo", Enumerable.Range(0, 16).ToArray());
        i.StartPositions.AddRange(r.PatternCursors());
        i.Name = r.String();
        if (v >= 2) { i.Width = r.Int32(); i.Height = r.Int32(); }
        for (int k = 0; k < 8; k++) i.PlayerController[k] = r.Int32();
        if (v >= 3)
            for (int k = 0; k < 8; k++)
            {
                int tribe = r.Int32(), colour = r.Int32(), team = r.Int32();
                i.Players[k] = (tribe, colour, team, v >= 6 ? r.Int32() : i.Players[k].Ai);
            }
        if (v >= 1) i.WinCondition = r.Int32();
        if (v >= 4) i.WaterPreset = r.Int32();
        if (v >= 5) i.MapType = r.Int32();
        if (v >= 7) { r.Section("Core UUID", 0); i.GuidValid = r.Bool(); i.Guid = r.Bytes(16); }
        else i.GuidValid = false;
        if (v >= 8)
        {
            i.NetworkGame = r.Bool();
            for (int k = 0; k < 8; k++) i.PlayerNames[k] = r.String();
        }
        i.SaveGeneration = v >= 9 ? r.Int32() : 0;
        if (v < 10) return;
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

    /// <summary>
    /// <c>NLogic::System::Load</c> S 00527d60 after the map info (read 2026-12-13): the id counter (<c>LogicId_LoadGlobal</c>), the
    /// running flag; in versions 1 to 5 a value the original reads and drops; from 4 the three times; before 8 the obsolete
    /// <c>TriggerSystem</c> (map-format.md §9.2); from 7 the tick counter. The original keeps none of the trigger system: it reads
    /// its tag, a bool and the count, and nothing of a record. [original-bug] S 00527d60: a file with a trigger desynchronises at its
    /// first record; the remake reads the records (<see cref="ReadTriggers"/>) into <see cref="S2mMap.Triggers"/>, which nothing
    /// plays or writes. Of the times the original clamps the accumulated time below the next tick's
    /// (<c>accumulated = next − 0.01</c> when it is not smaller), a value of the running logic that the reader keeps as stored.
    /// </summary>
    internal static void ReadLogic(TaggedReader r, S2mMap m)
    {
        int v = m.LogicVersion = r.Section("LogicSystem", 0, 1, 2, 3, 4, 5, 6, 7, 8);
        m.UidCounter = r.Int64(); m.Running = r.Bool();
        if (v is >= 1 and <= 5) r.Int32();
        if (v > 3) { m.FrameDelta = r.Single(); m.NextTickTime = r.Single(); m.AccumulatedTime = r.Single(); }
        if (v < 8) ReadTriggers(r, m);
        if (v > 6) m.TickCounter = r.UInt32();
    }

    /// <summary>
    /// The obsolete <c>TriggerSystem</c> of a <c>LogicSystem</c> before version 8: its tag, a bool, the count, then each record
    /// (<c>TriggerObject</c> version 1: the tag and a bool, the id, the trigger's type, its cell, a value, whether it is active, its
    /// name, its owner, a time). The original reads no record (<see cref="ReadLogic"/>); the record's layout is the S2-modders'
    /// "Settlers II AE map format" (<c>s2-map-format</c>, <c>src/logic.rs</c> <c>Trigger</c>) [inferred], which the one record of the
    /// prototype map <c>Presentation.s2m</c> matches byte for byte (map-format.md §9.2) [known].
    /// </summary>
    static void ReadTriggers(TaggedReader r, S2mMap m)
    {
        r.Section("TriggerSystem"); r.Bool();
        for (int n = r.Count(56); n > 0; n--)
        {
            r.Section("TriggerObject", 1); r.Bool();
            var id = r.Uniq();
            int type = r.Int32();
            var cell = r.PatternCursor();
            int value = r.Int32();
            bool active = r.Bool();
            string name = r.String();
            int owner = r.Int32();
            float time = r.Single();
            m.Triggers.Add(new MapTrigger(id, type, cell, value, active, name, owner, time));
        }
    }

    /// <summary>
    /// <c>NLogic::Ambients::Load</c> S 00536fd0: the ambient sounds, each its sound's property id and its cell.
    /// </summary>
    internal static void ReadAmbients(TaggedReader r, S2mMap m)
    {
        r.Section("Logic Ambients", 0); r.Bool();
        for (int n = r.Count(24); n > 0; n--) m.Ambients.Add(new Ambient(r.Int32(), r.PatternCursor()));
    }

    internal static void ReadMapSystem(TaggedReader r, S2mMap m)                       // NMap::System::Load S 00672030
    {
        r.Section("MapSystem", 0); r.Bool(); m.Width = r.Int32(); m.Height = r.Int32();
        if (m.Width <= 0 || m.Height <= 0 || m.Width > 4096 || m.Height > 4096) throw r.Fail($"map size {m.Width} x {m.Height}");
        r.Section("ElevationMap", 1); r.Bool();
        m.MinHeight = r.Int32(); m.VertexWidth = r.Int32(); m.VertexHeight = r.Int32();
        if (m.VertexWidth <= 0 || m.VertexHeight <= 0 || m.VertexWidth > 4 * 4096 + 1 || m.VertexHeight > 4 * 4096 + 1)
            throw r.Fail($"an elevation map of {m.VertexWidth} x {m.VertexHeight}");
        m.Heights = r.Int32s(m.VertexWidth * m.VertexHeight);
        r.Section("PatternMap", 0); r.Bool(); m.Patterns = r.Int32s(r.Count(4));
        r.Section("GridStatesMap", 0); r.Bool();
        m.GridStates = Array.ConvertAll(r.Int32s(r.Count(4)), v => unchecked((uint)v));
        r.Section("Map Resources", 0); r.Bool();
        // every layer has the map's size, checked before it is allocated (the original trusts each layer's own width and height)
        m.GroundResources = new GroundResource[r.Cells(r.Int32(), r.Int32(), 8, m.Width, m.Height)];
        for (int k = 0; k < m.GroundResources.Length; k++) m.GroundResources[k] = new GroundResource(r.Int32(), r.Int32());
        r.Section("Map Territory", 0); r.Bool(); m.Territory = r.Int32s(r.Cells(r.Int32(), r.Int32(), 4, m.Width, m.Height));
        int explorationVersion = r.Section("Map Exploration", 0, 1, 2); r.Bool();
        if (explorationVersion < 2)
        {
            // the original's: a byte flag widened to 4 bytes, for each of the eight player slots
            int cells = r.Cells(r.Int32(), r.Int32(), 4 * 8, m.Width, m.Height);
            for (int p = 0; p < 8; p++) m.Exploration[p] = Array.ConvertAll(r.Int32s(cells), v => v != 0 ? (byte)1 : (byte)0);
        }
        else ReadHeldExploration(r, m);
        r.Section("Map Continents", 1); r.Bool();   // Continents::Load S 006791b0
        m.Continent = r.Int32s(r.Cells(r.Int32(), r.Int32(), 4, m.Width, m.Height));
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

    internal static void ReadResources(TaggedReader r, S2mMap m)                       // NResources::System::Load S 00540fd0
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

    internal static void ReadDoodads(TaggedReader r, S2mMap m, Func<int, bool> hasLifetime)   // NDoodads::System::Load S 00544ef0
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

    /// <summary>
    /// <c>Map Exploration</c> v2, the remake's save form (<see cref="S2mWriter.Write(TaggedWriter, S2mMap, bool)"/>): the width
    /// and height, the count of the planes held, then per plane its player slot and one byte (0 or 1) per cell. A slot without a
    /// plane has explored nothing (an empty plane); <see cref="S2mMap.Exploration"/> keeps at least the original's eight slots.
    /// </summary>
    static void ReadHeldExploration(TaggedReader r, S2mMap m)
    {
        int cells = r.Cells(r.Int32(), r.Int32(), 0, m.Width, m.Height);
        for (int n = r.Count(4); n > 0; n--)
        {
            int slot = r.Int32();
            if (slot < 0 || slot > 0xffff) throw r.Fail($"an exploration plane of player slot {slot}");
            if (cells > r.Remaining) throw r.Fail($"an exploration plane of {cells} cells cannot fit in {r.Remaining} bytes");
            if (slot >= m.Exploration.Length)
            {
                int had = m.Exploration.Length;
                Array.Resize(ref m.Exploration, slot + 1);
                for (int p = had; p <= slot; p++) m.Exploration[p] = Array.Empty<byte>();
            }
            m.Exploration[slot] = r.Bytes(cells);
        }
    }

    static void ReadNavy(TaggedReader r, S2mMap m)                             // NNavy::System::Load S 005b4650
    {
        r.Section("Navy System", 3); r.Bool();
        for (int n = r.Count(8); n > 0; n--) m.Ships.Add(ReadShip(r, r.Int32()));
        r.Section("Navy ShipRoutes", 0); r.Bool();
        for (int n = r.Count(88); n > 0; n--)
        {
            int rv = r.Section("navy ShipRoute", 0, 1);                 // NavyShipRoute::Load S 005b7530
            var rt = new ShipRoute { Id = r.Uniq(), HarborA = r.Uniq(), HarborB = r.Uniq() };
            rt.Ships.AddRange(r.Refs("Logic ReferncesShip"));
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
            if (hv < 2) h.Ships.AddRange(r.Refs("Logic ReferncesShip"));
            if (hv > 0) h.Flag = r.Uniq();
            m.Harbors.Add(h);
        }
    }

    /// <summary>
    /// <c>NNavy::Ship::Load</c> S 005bb0f0 with the loaders it calls (navy.md §7): unique; construction; movement; state and its
    /// countdown; expedition; ship number; cargo; condition (version &gt; 0); military (version &gt; 1).
    /// </summary>
    static MapShip ReadShip(TaggedReader r, int owner)
    {
        var s = new MapShip { Owner = owner };
        int v = r.Section("Navy Ship", 0, 1, 2);
        s.Id = r.Uniq();
        int cv = r.Section("NavyConstruction", 0, 1, 2);                 // S 005ba520
        s.RemainingWork1 = r.Single(); s.RemainingWork2 = r.Single(); s.Constructor = r.Uniq();
        if (cv > 0) s.BuildCell = r.PatternCursor();
        if (cv > 1) s.Shipyard = r.Uniq();
        int mv = r.Section("Navy Movement", 0, 1);                      // S 005b9460
        r.Section("Navy Path", 0);                                      // NNavy::Path::Deserialize S 005bd8b0
        int pv = r.Section("Movement Path Base", 0, 1);                 // S 00772e40
        s.PathActive = r.Bool();
        if (pv == 0 || s.PathActive) { s.Path.AddRange(r.PatternCursors()); s.PathValid = r.Bool(); s.PathIndex = r.UInt32(); s.PathNew = r.Bool(); }
        s.Interrupted = r.Bool(); s.MarkedTile = r.PatternCursor(); s.TargetHarbor = r.Uniq(); s.Route = r.Uniq();
        s.AnchorSearchCooldown = r.Int32();
        if (mv > 0) s.MovementState = r.Int32();
        r.Section("Movement Base", 0);                                  // S 00772a30
        s.Cell = r.PatternCursor(); s.Target = r.PatternCursor(); s.Next = r.PatternCursor();
        r.Section("Movement Interpolator", 0);                          // S 00774a90
        s.InterpolatorProgress = r.Single(); s.InterpolatorCarryOver = r.Single(); s.InterpolatorStepRate = r.Single();
        s.State = r.Int32(); s.StateCountdown = r.Int32();
        r.Section("Navy Expedition", 0);                                // S 005b7d90
        s.ExpeditionActive = r.Bool();
        s.ExpeditionOrders.AddRange(r.Refs("Order Container"));         // NVillage::OrderContainer::Load S 0055be40
        r.Section("Transport Need Goods", 0);                           // NTransport::NeedGoods::Load S 0064ec20
        for (int n = r.Count(24); n > 0; n--) s.ExpeditionNeeds.Add((r.Int32(), r.Uniq()));   // NeedGoodElement::Load S 0064e100
        s.ExpeditionUnits.AddRange(r.Refs("Settlers Container"));       // NLogic::ReferencesSettler::Load S 0053dab0
        s.ExpeditionState = r.Int32();
        s.ShipNumber = r.UInt32();
        int gv = r.Section("Navy Cargo", 0, 1);                          // S 005bcb40
        if (gv == 0) throw r.Fail("a ship's cargo of version 0 (an NLogic::Stock first) is not read");
        r.Section("Package Container", 0);                              // NTransport::PackageContainer::Load S 0064e000
        s.PackagesActive = r.Bool();
        for (int n = r.Int32(); n > 0; n--) s.Packages.Add(r.Uniq());
        s.Settlers.AddRange(r.Refs("Settlers Container"));
        if (v > 0) { r.Section("Navy Condition", 0); s.Condition = r.Int32(); }   // S 005bdc00
        if (v > 1)
        {
            r.Section("Navy Military", 0);                              // S 005b9d90
            s.MilitaryActive = r.Bool();
            s.MilitarySoldiers.AddRange(r.Refs("Settlers Container"));
            s.MilitaryFight = r.Uniq();
            s.MilitaryState = r.Int32();
        }
        return s;
    }

    /// <summary>
    /// A reference list (<c>NLogic::References*::Load</c>): the tag, a u32 count, then each <c>Unique</c>.
    /// </summary>
    static List<long?> Refs(this TaggedReader r, string tag)
    {
        r.Section(tag, 0);
        var ids = new List<long?>();
        for (int n = r.Count(20); n > 0; n--) ids.Add(r.Uniq());
        return ids;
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
    internal static void ExpectZeroTail(this TaggedReader r)
    {
        var rest = r.Peek(r.Remaining);
        if (rest.IndexOfAnyExcept((byte)0) >= 0) throw r.Fail($"{rest.Length} bytes after the last section are not zero");
    }
}
