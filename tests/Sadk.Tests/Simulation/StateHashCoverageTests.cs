using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Core.Game;
using Core.Game.AI;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The drift guard of the state hash (<see cref="World.ComputeStateHash"/>, the remake's, sim-boundary.md §10): in a running
/// match on MP_6P_ship_ahoi with computer players and ships, every mutable field of the main simulation entities (and of the
/// objects they own, five levels down; a referenced entity counts under its own type) is changed in turn, and the state hash
/// must change with it. A field the hash does not see is state a save, a load or a desync check could lose without a test
/// noticing. The fields that are not state, or that the sampled match cannot show, are matched by <see cref="Exempt"/> with
/// the reason. The probe changes values (numbers, flags, enums, cells, ids, strings, and the first entries of arrays, lists
/// and dictionaries of them); it does not add or remove entries.
/// </summary>
public sealed class StateHashCoverageTests(ITestOutputHelper output)
{
    /// <summary>
    /// The field paths (from the entity's type, as the probe names them) that may leave the state hash unchanged, as patterns,
    /// with the reason.
    /// </summary>
    static readonly (Regex Path, string Reason)[] Exempt =
    {
        // a player's stocks (GoodStock) are not exempt: the checksum takes their flag (Stock::Store S 00539850)
        (new(@"^(?!Player\.).*\.LoadFlag$"), "a stock's mode switch for the next load; the original's checksum leaves it out (Logic/Stock.cs)"),
        (new(@"^Building\.(Construction\.Stock|Upgrade\.Site\.Stock|Training\.(Required|Unrequired)Goods)\.TotalUnits$"),
            "the tally of a stock that is neither saved nor hashed; the load rebuilds it from the entries"),
        (new(@"^(Building|Flag|Package|Ship|Street|ShipRoute|Harbour)\.FinePos$"), "the sample vertex of the cell, or the carrier's or flag's"),
        (new(@"^(Package|Ship|Street|ShipRoute)\.Cell$"), "derived: the flag's or carrier's cell, the ship movement's, the path's"),
        (new(@"^(Flag|Package|Ship|Street|ShipRoute)\.TypeId$"), "a building's type only; −1 for the other entities"),
        (new(@"^(Flag|Street)\.Owner$"), "hashed through the per-player lists the flags and streets are kept in"),
        (new(@"^Flag\.(searchMark|searchStamp|stamps\..*)$"),
            "the search marks are scratch: every search and flood fill resets its owner's marks before it reads (Flag.SearchMark)"),
        (new(@"^ShipRoute\.Owner$"), "never assigned (−1)"),
        (new(@"^(Building|Flag|Harbour|Package|Ship|ShipRoute|Street)\.direction$"),
            "never set: only the kinds of MapDirections.Kinds have one, and their hash is MapDirections' (DirectionTests)"),
        (new(@"^(Player|AiPlayer)\.Slot$"), "the slot's position in the table"),
        (new(@"^Building\.Military\.Slots\[\]\.Index$"), "the slot's position, fixed at construction"),
        (new(@"^Building\.RemovalReason$"), "the removal event's reason, set right before the removal"),
        (new(@"^Building\.sacrifice\.ResearchRef$"), "hashed for sacrifice buildings only"),
        (new(@"^Building\.TerritoryBonus$"), "derived from the owner's sacrifice modifiers; the load rebuilds it"),
        (new(@"^Building\.Upgrade\.(Builder|Site\.(Paused|RemainingA|RemainingB))$"), "hashed while an upgrade runs only"),
        (new(@"^Building\.(viewFlagSoldiers|ViewZone)$"), "the flag view's cache of the garrison"),
        (new(@"^(Worker|Carrier|Constructor|Soldier|Building|Package|Ship)\.(RenderMarked|RenderWatched|InputsMarked|InputsWatched|WatchListed|CollectedIn|InputsCollectedIn)$"),
            "the marks of the render inputs and the collection they were taken in (presentation, sim-boundary.md \"The marks\")"),
        (new(@"^Building\.maxHitpoints$"), "the type's health, pinned between an upgrade's type change and its rescale (the original keeps it neither)"),
        (new(@"^(Worker|Carrier|Constructor|Soldier)\.(Heading|LastSample|PathCells|PathWithoutCells\.Id|PathChangedSinceCollect)$"), "the motion output's (presentation)"),
        (new(@"^Ship\.LastSample$"), "the motion output's (presentation)"),
        (new(@"^Building\.AnnouncedSiteStock$|^Package\.AnnouncedHolder$|^ShipRoute\.AnnouncedServed$"),
            "the render inputs announced last (presentation)"),
        (new(@"^(Worker|Carrier|Constructor|Soldier|Building|Ship)\.InputsSlot(\..*)?$"), "a change stream's last announced values (presentation, docs/remake/mod-api.md §5.3)"),
        (new(@"^Deposit\.(Announced|Watched)$|^Animal\.LastSample$"), "the growth course announced last and the motion output's (presentation)"),
        (new(@"\.Movement\.RenderDirty$"), "presentation; the load derives it from the interpolator"),
        (new(@"\.Movement\.LoadedWithoutTail$"), "a load-time marker: set by the load of one of the original's saves, cleared by its post-load before any tick"),
        (new(@"\.Rough\.Path\.Street\.leg\[\]$"), "the street path's leg buffer, scratch"),
        (new(@"^(Worker|Carrier|Constructor|Soldier)\.UniqueId$"), "the movie core's copy of the settler's id"),
        (new(@"\.(clearLookAt|finishOnSecondStart|firstStep|secondStep)$"), "an idle walk's constructor constants"),
        (new(@"\.(pickup|drop)\.times$"), "the handling times from the game config"),
        (new(@"^Soldier\.Order\.(IndexCategory|IndexPlayer)$|^NeedGood\.IndexedCategory$"), "index bookkeeping; the load rebuilds the index"),
        (new(@"^Soldier\.Order\.StreetFlag$"), "the street's start flag; the load derives it"),
        (new(@"^Soldier\.pending$|^Package\.Loaded(Flag|TargetBuilding)$"), "load scratch, cleared by the relink"),
        (new(@"^Player\.Arrangement\.groups\[\]\.Entries\[\]\.Used$"), "scratch within one order selection, false between ticks"),
        (new(@"^AiPlayer\.NeedsConstruction\.(existingScratch|plannedScratch)\{\}$"), "the construction choice's scratch, emptied at each call"),
        (new(@"^AiPlayer\.NeedCreation\.stageGoods\[\]$"), "the build order's stage goods, scratch: cleared before each stage's needs are asked"),
        (new(@"^Player\.BuildingCounts\{\}$"), "the count cache the player update refills"),
        (new(@"^Player\.(Stock|MobileStock)\.ChangeStamp$"), "a change counter the original never reads"),
        (new(@"^AiBuilding\.Is\w+$"), "from the building's type"),
        (new(@"^AiHarbor\.Cell$"), "the cell of the harbour's flag"),
        (new(@"^AiNeed\.Enable(Deposits|Fields)$"), "from the good"),
        (new(@"^AiPlayer\.StartContinentId$"), "the continent of the hashed start cell"),
        (new(@"^AiPlayer\.((Cells\.(clearing\.Producer[AB]|depotCreation\.DepotType))|Construction\.(Hunter\.HunterType|SacrificeSite\.SacrificeGood|Forester\.ForesterType|Ships\.(ShipGood|ShipyardType))|FoodArrangement\.StoneMine|GoodsArrangement\.goods\[\]|Military\.((MilitaryCreation|Upgrade)\.Ranking\.rankToType\[\]|Casern\.CasernType|Catapults\.(BuildingType|ProductGood))|ProductionControl\.(constructionInputs\[\]|fishingProduct|plantedGood|secondCarrierId))$"),
            "looked up from the tribe and the registry at the activation and again by the load"),
        (new(@"^AiPlayer\.(LowResResourceAdds|ResourceAdds)\.width$"), "the map's"),
        (new(@"^AiPlayer\.SacrificeManager\.State\."), "rebuilt at the start of every sacrifice update (S 0059cf60), not saved"),
        (new(@"^AiPlayer\.Construction\.Streets\.(pathCells\[\]|plan\.)"), "the street construction's kept plan and path buffer: restarted before every use (AiStreetPlan.Restart; the original makes a new plan per call, S 005a9930), not saved"),
        (new(@"^AiPlayer\.Construction\.Building\.Search\.waterCost\.maxDepth$"), "the kept step cost's search depth, fixed when it is made"),
        (new(@"^AiPlayer\.NeedsArrangement\.(consumerSpans|holders)\[\]$"), "the need placement's kept buffers, cleared before every placement"),
        (new(@"^AiPlayer\.schedule\.Alone$"), "the task schedule's cache, built from the profile and the slots' layers: whether the direct path runs"),
    };

    sealed class Probe(World world)
    {
        readonly uint baseline = world.ComputeStateHash();
        readonly HashSet<object> visited = new(ReferenceEqualityComparer.Instance);
        public readonly SortedDictionary<string, bool> Seen = new(StringComparer.Ordinal);
        public readonly SortedSet<string> Throws = new(StringComparer.Ordinal);
        public readonly SortedSet<string> Skipped = new(StringComparer.Ordinal);
        public int RestoreFailed;
        public uint Baseline => baseline;

        static bool Opaque(Type t) =>
            typeof(Def).IsAssignableFrom(t) || typeof(RegistryEntry).IsAssignableFrom(t) || typeof(World).IsAssignableFrom(t)
            || typeof(SimSystem).IsAssignableFrom(t) || typeof(Delegate).IsAssignableFrom(t) || typeof(Type).IsAssignableFrom(t)
            || typeof(Sadk.Engine.Registry.Registry).IsAssignableFrom(t) || t.IsInterface || t.IsPointer
            || t.Name is "WalkWorld" or "AStar"    // the movement's services and the searches' scratch
            || t.Name is "FlagSearchStamps"        // the street net's search stamps: a flag's effective mark is hashed, its
                                                   // stamp table and change counter are the searches' bookkeeping
            || t == typeof(Core.Game.Village.Orders.OrderCategory)    // a kind's resolved entry (mods.md §14.6), fixed
                                                   // for the match as a definition is; an order hashes its category's id
            || typeof(Sadk.Engine.Registry.DefSection).IsAssignableFrom(t);   // a definition's section (a computer player's
                                                   // periods, AiPlayer.Periods): registry data, in the registry checksum

        /// <summary>
        /// An entity of its own: a field that references one is a link, and the entity's fields are named from its own type.
        /// </summary>
        static bool IsEntity(Type t) =>
            typeof(Core.Game.Entities.MapEntity).IsAssignableFrom(t) || typeof(Settler).IsAssignableFrom(t)
            || t == typeof(AiBuilding) || t == typeof(AiCell) || t == typeof(AiNeed) || t == typeof(AiHarbor) || t == typeof(AiProduction);

        void Descend(object item, int depth, string path)
        {
            var t = item.GetType();
            if (Opaque(t)) return;
            Visit(item, depth + 1, IsEntity(t) ? TypeName(t) : path);
        }

        static IEnumerable<FieldInfo> FieldsOf(Type t)
        {
            for (var c = t; c is not null && c != typeof(object); c = c.BaseType)
                foreach (var f in c.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
                    yield return f;
        }

        static string Name(FieldInfo f)
        {
            string n = f.Name;
            if (n.StartsWith('<') && n.IndexOf('>') is int i and > 0) n = n[1..i];
            return n;
        }

        public static string TypeName(Type t) => t.IsGenericType ? t.Name[..t.Name.IndexOf('`')] : t.Name;

        /// <summary>
        /// A changed copy of a value, or null when the type is not one the probe changes.
        /// </summary>
        static object? Changed(object? value, Type t, int depth = 0)
        {
            if (depth > 3) return null;
            var u = Nullable.GetUnderlyingType(t);
            if (u is not null) return value is null ? Activator.CreateInstance(u) : Changed(value, u, depth + 1);
            if (t == typeof(bool)) return !(bool)value!;
            if (t == typeof(int)) return (int)value! + 1;
            if (t == typeof(uint)) return (uint)value! + 1;
            if (t == typeof(long)) return (long)value! + 1;
            if (t == typeof(ulong)) return (ulong)value! + 1;
            if (t == typeof(short)) return (short)((short)value! + 1);
            if (t == typeof(ushort)) return (ushort)((ushort)value! + 1);
            if (t == typeof(byte)) return (byte)((byte)value! + 1);
            if (t == typeof(sbyte)) return (sbyte)((sbyte)value! + 1);
            if (t == typeof(float)) return (float)value! + 1.5f;
            if (t == typeof(double)) return (double)value! + 1.5;
            if (t == typeof(string)) return (string?)value + "x";
            if (t.IsEnum)
            {
                var under = Enum.GetUnderlyingType(t);
                var n = System.Convert.ToInt64(value) + 1;
                return Enum.ToObject(t, System.Convert.ChangeType(n, under));
            }
            if (t.IsValueType && !t.IsPrimitive)
            {
                var copy = System.Runtime.CompilerServices.RuntimeHelpers.GetObjectValue(value)!;   // a boxed copy
                foreach (var f in FieldsOf(t))
                {
                    if (Changed(f.GetValue(copy), f.FieldType, depth + 1) is { } c)
                    {
                        f.SetValue(copy, c);
                        return copy;
                    }
                }
            }
            return null;
        }

        // whether the hash moves with a field; a field it moved with on an earlier sample is not tried again (a try hashes the
        // whole world twice)
        bool Moves(string name, Func<object?> get, Action<object?> set, Type t, out bool threw)
        {
            threw = false;
            if (Seen.GetValueOrDefault(name)) return true;
            var old = get();
            if (Changed(old, t) is not { } changed) return false;
            try
            {
                set(changed);
                uint h;
                try { h = world.ComputeStateHash(); }
                catch { threw = true; return false; }
                return h != baseline;
            }
            finally
            {
                set(old);
                if (world.ComputeStateHash() != baseline) RestoreFailed++;
            }
        }

        void Note(string name, bool moved)
        {
            Seen[name] = Seen.TryGetValue(name, out var m) ? m || moved : moved;
        }

        public void Visit(object o, int depth, string path)
        {
            if (depth > 5 || !visited.Add(o)) return;
            var t = o.GetType();
            if (t.IsArray || o is IDictionary) return;
            if (o is IList list)
            {
                var et = t.IsGenericType ? t.GetGenericArguments()[0] : typeof(object);
                if (list.Count == 0 || list.IsReadOnly) return;
                if (Changed(list[0], et) is not null)
                    return;   // lists of values: owned by their field, see VisitField
                for (int i = 0; i < Math.Min(list.Count, 2); i++)
                    if (list[i] is { } item) Descend(item, depth, path + "[]");
                return;
            }
            foreach (var f in FieldsOf(t))
            {
                if (f.IsLiteral) continue;
                var name = $"{path}.{Name(f)}";
                var ft = f.FieldType;
                if (Opaque(ft)) continue;
                var value = f.GetValue(o);
                if (Changed(value, ft) is not null || Nullable.GetUnderlyingType(ft) is not null)
                {
                    bool moved = Moves(name, () => f.GetValue(o), v => f.SetValue(o, v), ft, out bool threw);
                    if (threw) Throws.Add(name);
                    Note(name, moved);
                    continue;
                }
                if (value is null) continue;
                if (ft.IsValueType)
                {
                    Skipped.Add(name);
                    continue;
                }
                if (value is Array a)
                {
                    var et = ft.GetElementType()!;
                    if (a.Rank != 1 || a.Length == 0) continue;
                    if (Changed(a.GetValue(0), et) is not null)
                    {
                        bool moved = false;
                        for (int i = 0; i < Math.Min(a.Length, 4) && !moved; i++)
                        {
                            int k = i;
                            moved = Moves(name + "[]", () => a.GetValue(k), v => a.SetValue(v, k), et, out bool threw);
                            if (threw) Throws.Add(name + "[]");
                        }
                        Note(name + "[]", moved);
                    }
                    else
                        for (int i = 0; i < Math.Min(a.Length, 2); i++)
                            if (a.GetValue(i) is { } item) Descend(item, depth, name + "[]");
                    continue;
                }
                if (value is IList l && l.Count > 0 && !l.IsReadOnly && ft.IsGenericType)
                {
                    var et = ft.GetGenericArguments()[0];
                    if (Changed(l[0], et) is not null)
                    {
                        bool moved = Moves(name + "[]", () => l[0], v => l[0] = v, et, out bool threw);
                        if (threw) Throws.Add(name + "[]");
                        Note(name + "[]", moved);
                        continue;
                    }
                }
                if (value is IDictionary d && ft.IsGenericType && ft.GetGenericArguments() is { Length: 2 } kv && d.Count > 0)
                {
                    var key = d.Keys.Cast<object>().First();
                    if (Changed(d[key], kv[1]) is not null)
                    {
                        bool moved = Moves(name + "{}", () => d[key], v => d[key] = v, kv[1], out bool threw);
                        if (threw) Throws.Add(name + "{}");
                        Note(name + "{}", moved);
                    }
                    else
                        foreach (var item in d.Values.Cast<object?>().Take(2))
                            if (item is not null) Descend(item, depth, name + "{}");
                    continue;
                }
                if (value is IDictionary or IEnumerable and not string and not IList) { Skipped.Add(name); continue; }
                Descend(value, depth, name);
            }
        }
    }

    [Heavy]
    [Fact]
    public void EveryMutableFieldOfTheEntitiesMovesTheStateHash()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map, MatchKit.Setup(map, (i, s) => i == 0 ? s with { Kind = SlotKind.Computer } : s));
        world.TakeEvents();
        void Step()
        {
            world.BeginTick();
            world.UpdateSystems();
            world.TakeEvents();
        }
        Step();
        var navy = world.System<NavySystem>();
        foreach (var h in navy.Harbours.Where(h => h.Owner >= 0).OrderBy(h => h.Id.Value).ToList())
            navy.CreateShip(h.Owner, h.Exits[0].Cell);
        for (int i = 0; i < 2500; i++) Step();
        Assert.Equal(world.ComputeStateHash(), world.ComputeStateHash());

        var probe = new Probe(world);
        var roots = new List<object>();
        IEnumerable<object> Sample<T>(IEnumerable<T> items) where T : notnull =>
            items.GroupBy(x => x.GetType()).SelectMany(g => g.Take(3)).Cast<object>();
        var village = world.System<VillageSystem>();
        roots.AddRange(Sample(village.Buildings));
        roots.AddRange(Sample(world.System<SettlerSystem>().All));
        var transport = world.System<TransportSystem>();
        roots.AddRange(Sample(transport.Packages));
        roots.AddRange(Sample(transport.FreePackages));
        roots.AddRange(Sample(transport.Needs));
        var net = world.System<StreetNetSystem>();
        roots.AddRange(Sample(net.Flags.OrderBy(f => f.Id.Value)));
        roots.AddRange(Sample(Enumerable.Range(0, PlayerTable.SlotCount).SelectMany(net.Streets)));
        roots.AddRange(Sample(navy.Ships));
        roots.AddRange(Sample(navy.Harbours));
        roots.AddRange(Sample(navy.Routes));
        var military = world.System<MilitarySystem>();
        roots.AddRange(Sample(military.Fights));
        roots.AddRange(Sample(military.Projectiles));
        var players = world.System<PlayerTable>();
        roots.AddRange(Enumerable.Range(0, PlayerTable.SlotCount).Select(i => (object)players[i]).Take(2));
        roots.AddRange(world.System<ComputerPlayerSystem>().AiPlayers.Where(a => a.Active).Take(1));
        output.WriteLine($"{roots.Count} roots: {string.Join(", ", roots.GroupBy(r => r.GetType().Name).Select(g => $"{g.Key} {g.Count()}"))}");
        foreach (var r in roots) probe.Visit(r, 0, Probe.TypeName(r.GetType()));

        var missing = probe.Seen.Where(kv => !kv.Value && !Exempt.Any(e => e.Path.IsMatch(kv.Key))).Select(kv => kv.Key).ToList();
        output.WriteLine($"{probe.Seen.Count} fields probed, {probe.Seen.Count(kv => kv.Value)} move the hash, {missing.Count} do not:");
        foreach (var m in missing) output.WriteLine($"  {m}");
        if (probe.Throws.Count > 0) output.WriteLine($"the hash throws after changing: {string.Join(", ", probe.Throws)}");
        output.WriteLine($"collections not probed: {string.Join(", ", probe.Skipped)}");
        Assert.Equal(0, probe.RestoreFailed);
        Assert.Equal(probe.Baseline, world.ComputeStateHash());
        Assert.Empty(probe.Throws);
        Assert.Empty(missing);
    }
}
