using System.Security.Cryptography;
using Core.Game;
using Core.Game.Map;
using Core.Game.MapScript;
using Core.Game.Military;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The regression capture of a round (docs/development.md "The regression capture"): eight sessions of core.game alone, each
/// writing a capture of its run to <c>&lt;SADK_FAITHFUL_CAPTURE&gt;/&lt;session&gt;.txt</c>: the lockstep's check of every net
/// tick (<see cref="NetTickCheck"/>), the state hash every 25 ticks, every save section's bytes hashed every 500 ticks, and every 2000 ticks a save that is
/// loaded, saved again and continued from the loaded world (a campaign session is not reloaded: a loaded campaign world needs
/// its map script's source, which a save does not carry). A round captures on <c>origin/master</c> and on its branch and
/// compares the folders; every difference is a change of the simulation that a named change of the round explains. Without the
/// variable the tests return at once.
/// <para>
/// The sessions: a god building every type of its tribe on sp04_hayfield, six computer players on MP_6P_middle_of_nowhere and
/// on MP_6P_ship_ahoi, fights with bows and sacrifices on MP_2P_steinfjord, an expedition and a sea attack (the navy sessions),
/// the campaign map C01 with its script. Each plan
/// decides from the world's state at a tick, so both captures issue the same commands as long as the simulation agrees.
/// </para>
/// </summary>
public static partial class FaithfulCapture
{
    /// <summary>
    /// The environment variable naming the folder the captures are written to.
    /// </summary>
    public const string Variable = "SADK_FAITHFUL_CAPTURE";

    const int StateEvery = 25, SectionsEvery = 500, ReloadEvery = 2000;

    sealed class Session(string name, (SimHost Host, OfflineTransport Transport) host, bool reload, bool fences)
    {
        public bool Fences { get; } = fences;
        public string Name { get; } = name;
        public SimHost Host { get; private set; } = host.Host;
        public OfflineTransport Transport { get; private set; } = host.Transport;
        public World World => Host.World;
        public bool Reload { get; } = reload;
        public List<string> Lines { get; } = new();

        /// <summary>
        /// A command of the local player (0) runs at once, between two ticks; another player's waits for the next tick's gap.
        /// </summary>
        public void Submit(IGameCommand command, int player = 0)
        {
            if (player == 0) Host.Submit(command, force: true);
            else Transport.Submit(player, command);
        }

        public void Reloaded((SimHost Host, OfflineTransport Transport) host) => (Host, Transport) = host;
    }

    static string? Folder => Environment.GetEnvironmentVariable(Variable) is { Length: > 0 } f ? f : null;

    static void Run(ITestOutputHelper output, string name, World world, int ticks, Action<Session> plan, bool reload = true,
        bool fences = true)
    {
        var s = new Session(name, Host(world, fences), reload, fences);
        s.Host.Flush();
        while (s.World.Tick < ticks)
        {
            plan(s);
            NetTickCheck? check = null;
            foreach (var r in s.Host.Step(1).Records)
            {
                check ??= r.Checksum;
                if (r.Events.ToArray().Any(e => e is ScriptUi { Function: "menu.startCinematic" })) s.Submit(new CinematicFinished());
            }
            int t = s.World.Tick;
            // the net tick's check (offline every tick closes a net tick at speed 1; a faster session's ticks between write none)
            if (check is { } c) s.Lines.Add($"{t} c {c}");
            if (t % StateEvery == 0) s.Lines.Add($"{t} s {s.World.ComputeStateHash():x8}");
            if (t % SectionsEvery == 0)
            {
                foreach (var system in s.World.Systems)
                    if (system is ISaveSection section)
                    {
                        var w = new SaveWriter();
                        section.Save(w);
                        s.Lines.Add($"{t} save {system.Id} {Hash(w.ToArray())}");
                    }
                s.Lines.Add($"{t} note {Note(s.World)}");
                output.WriteLine($"{name} @{t}: {Note(s.World)}");
            }
            if (s.Reload && t % ReloadEvery == 0) Reload(s);
        }
        Directory.CreateDirectory(Folder!);
        File.WriteAllLines(Path.Combine(Folder!, name + ".txt"), s.Lines);
    }

    static void Reload(Session s)
    {
        var bytes = s.Host.Save();
        var file = SadkContainer.Decrypt(SadkContainer.Encrypt(bytes, "capture.aav"), "capture.aav");
        var loaded = World.Load(s.World.Catalog, MatchKit.Registry, SaveGame.Parse(file, MatchKit.Registry));
        var host = Host(loaded, s.Fences);
        host.Host.Flush();
        var again = host.Host.Save();
        s.Lines.Add($"{s.World.Tick} reload {Hash(bytes)} {Resaved(s, bytes, again)}");
        foreach (var w in loaded.BuildWarnings) s.Lines.Add($"{s.World.Tick} warning {w}");
        s.Reloaded(host);
    }

    /// <summary>
    /// How the save of the loaded world compares with the save it was loaded from: <c>same</c>; or, when the saved world held
    /// streets still being laid (a street placement a player has not finished: no end flag yet), which a load removes
    /// (<c>NNet::System::PostLoad</c> S 006654f0, <see cref="StreetNetSystem.PostLoad"/>), <c>same-without-N-open-streets</c>
    /// when the loaded world's save loads and saves to itself; else the offset of the first difference.
    /// </summary>
    static string Resaved(Session s, byte[] bytes, byte[] again)
    {
        if (again.AsSpan().SequenceEqual(bytes)) return "same";
        var net = s.World.System<StreetNetSystem>();
        int open = Enumerable.Range(0, PlayerTable.SlotCount).Sum(p => net.Streets(p).Count(street => !street.Attached));
        if (open > 0)
        {
            var second = Host(World.Load(s.World.Catalog, MatchKit.Registry, SaveGame.Parse(again, MatchKit.Registry)), s.Fences);
            second.Host.Flush();
            if (second.Host.Save().AsSpan().SequenceEqual(again)) return $"same-without-{open}-open-streets";
        }
        return $"resaved-differs-at-{again.AsSpan().CommonPrefixLength(bytes):x}";
    }

    /// <summary>
    /// The host as the game runs it (<see cref="MatchKit.GameSpeedHost"/>) and its transport; without the fences for a plan that changes the
    /// world between ticks, as the mechanics' tests do.
    /// </summary>
    static (SimHost Host, OfflineTransport Transport) Host(World world, bool fences)
    {
        var transport = new OfflineTransport(world.Catalog.Commands);
        var options = SimKit.Options(world.System<VillageSystem>().GameConfig.GameSpeed);
        return (new SimHost(world, transport, fences ? options : options with { Fences = false }), transport);
    }

    /// <summary>
    /// What a session has come to, for a reader of the capture: the buildings per player, the fights, the running sacrifices.
    /// </summary>
    static string Note(World world)
    {
        var perOwner = world.System<VillageSystem>().Buildings.GroupBy(b => b.Owner).OrderBy(g => g.Key).Select(g => $"{g.Key}:{g.Count()}");
        var sacrifices = world.System<SacrificeSystem>();
        int running = Enumerable.Range(0, 8).Sum(p => sacrifices.RunningOf(p).Count);
        return $"buildings {string.Join(",", perOwner)} fights {world.System<MilitarySystem>().Fights.Count} sacrifices {running}";
    }

    static string Hash(byte[] bytes) => System.Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant();

    static Building? FirstOf(World world, int player) => world.System<VillageSystem>().Buildings.FirstOrDefault(b => b.Owner == player);

    /// <summary>
    /// A place command for <paramref name="type"/> on the first cell of the spiral around <paramref name="centre"/> that the
    /// place command's test allows, or nothing.
    /// </summary>
    static PlaceBuilding? PlaceNear(World world, RegistryEntry type, int player, MapPos centre, int radius, Func<MapPos, bool>? accept = null)
    {
        var q = world.System<MapSystem>().Query;
        foreach (var c in HexGrid.Spiral(centre, radius))
            if ((accept is null || accept(c)) && q.CanPlaceBuildingTypeAt((BuildingDef)type.Definition, c, player))
                return new PlaceBuilding(type.OriginalId!.Value, c.X, c.Y);
        return null;
    }

    static void ConnectToCastle(Session s, Building b, int player)
    {
        var net = s.World.System<StreetNetSystem>();
        if (FirstOf(s.World, player) is not { } castle || net.FlagById(b.EntranceFlag) is not { } from
            || net.FlagById(castle.EntranceFlag) is not { } to) return;
        s.Submit(new StartStreet(from.Cell.X, from.Cell.Y, false), player);
        s.Submit(new ExtendStreet(to.Cell.X, to.Cell.Y), player);
    }

    /// <summary>
    /// A god (player 0, the computers playing the other slots) places every type of its tribe that it has none of, around its
    /// castle, every 300 ticks, and connects each new building to the castle.
    /// </summary>
    public sealed class GodBuildsEverything(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            var map = MatchKit.Map("sp04_hayfield");
            var connected = new HashSet<EntityId>();
            Run(output, "god-hayfield", MatchKit.Build(map, MatchKit.Setup(map) with { GodPlayers = new[] { 0 } }), 6000, s =>
            {
                var village = s.World.System<VillageSystem>();
                if (s.World.Tick % 300 == 1 && FirstOf(s.World, 0) is { } castle)
                    foreach (var r in s.World.System<PlayerTable>()[0].TribeDef!.Buildings)
                        if (r.Entry is { OriginalId: not null } type && village.Buildings.All(b => b.Owner != 0 || b.Type != type)
                            && PlaceNear(s.World, type, 0, castle.Cell, 20) is { } place)
                            s.Submit(place);
                if (s.World.Tick % 300 == 2)
                    foreach (var b in village.Buildings.Where(b => b.Owner == 0 && connected.Add(b.Id)).ToList())
                        ConnectToCastle(s, b, 0);
            });
        }
    }

    static void SixComputers(ITestOutputHelper output, string mapName)
    {
        var map = MatchKit.Map(mapName);
        var setup = MatchKit.Setup(map, (_, s) => s.Kind == SlotKind.LocalHuman ? s with { Kind = SlotKind.Computer } : s);
        Run(output, "ai-" + mapName, MatchKit.Build(map, setup), 12000, _ => { });
    }

    /// <summary>
    /// Six computer players on MP_6P_middle_of_nowhere.
    /// </summary>
    public sealed class ComputersMiddleOfNowhere(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            SixComputers(output, "MP_6P_middle_of_nowhere");
        }
    }

    /// <summary>
    /// Six computer players on MP_6P_ship_ahoi.
    /// </summary>
    public sealed class ComputersShipAhoi(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            SixComputers(output, "MP_6P_ship_ahoi");
        }
    }

    /// <summary>
    /// Two gods on MP_2P_steinfjord (no computer): three guard houses of player 0 and two of player 1, connected; at tick 400
    /// both switch to bows; from tick 1500 player 0 attacks player 1's buildings, one attack every 500 ticks.
    /// </summary>
    public sealed class BowFights(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            var map = MatchKit.Map("MP_2P_steinfjord");
            var guard = MatchKit.Registry.Get(BaseKinds.Building, "guardHouse");
            var placed = new List<MapPos>();
            Run(output, "bows-steinfjord", MatchKit.Build(map, MatchKit.WithoutComputers(map) with { GodPlayers = new[] { 0, 1 } }), 6000, s =>
            {
                var village = s.World.System<VillageSystem>();
                int t = s.World.Tick;
                if (t <= 4 && t >= 0)
                {
                    var (player, centre) = t switch
                    {
                        0 => (0, new MapPos(52, 56)), 1 => (0, new MapPos(53, 60)), 2 => (0, new MapPos(53, 52)),
                        3 => (1, new MapPos(62, 56)), _ => (1, new MapPos(64, 52)),
                    };
                    if (PlaceNear(s.World, guard, player, centre, 3, c => placed.All(p => HexGrid.Distance(p, c) >= 3)) is { } place)
                    {
                        placed.Add(new MapPos(place.X, place.Y));
                        s.Submit(place, player);
                    }
                }
                if (t == 10)
                    foreach (var b in village.Buildings.Where(b => b.Type == guard).ToList()) ConnectToCastle(s, b, b.Owner);
                if (t == 400)
                    foreach (var b in village.Buildings.Where(b => b.Type == guard).ToList()) s.Submit(new ToggleSoldierKind(b.Id.Value), b.Owner);
                if (t >= 1500 && t % 500 == 0
                    && village.Buildings.FirstOrDefault(b => b.Owner == 1 && b.Type == guard) is { } target)
                    s.Submit(new StartAttack(target.Id.Value, 1f));
            });
        }
    }

    /// <summary>
    /// MP_2P_steinfjord with its computer player: player 0 gets an olympic flame (placed as the scripts and the editor place
    /// buildings), orders a good exchange and the carriers' speed in turn, its cost goods delivered at once, and researches
    /// the territory expansion and orders it once researched.
    /// </summary>
    public sealed class Sacrifices(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            var map = MatchKit.Map("MP_2P_steinfjord");
            var registry = MatchKit.Registry;
            var flameType = registry.Get(BaseKinds.Building, "sacrificeOlympicFlame");
            var cycle = new[] { registry.Get(BaseKinds.Sacrifice, "sacrifice_GE_fishScots"), registry.Get(BaseKinds.Sacrifice, "sacrifice_carrierSpeed") };
            var research = registry.Get(BaseKinds.Sacrifice, "sacrifice_expandTerritoryScots");
            EntityId flameId = EntityId.None;
            int ordered = 0;
            Run(output, "sacrifices-steinfjord", MatchKit.Build(map), 6000, s =>
            {
                var village = s.World.System<VillageSystem>();
                var sacrifices = s.World.System<SacrificeSystem>();
                int t = s.World.Tick;
                if (t == 2 && FirstOf(s.World, 0) is { } castle)
                {
                    var m = s.World.System<MapSystem>();
                    var def = (BuildingDef)flameType.Definition;
                    var cell = HexGrid.Spiral(castle.Cell, 16).FirstOrDefault(c => HexGrid.Distance(c, castle.Cell) >= 4
                        && (m.Query.CanPlaceBuildingTypeAt(def, c, 0) || (m.InMap(c) && m.TerritoryAt(c) == 0
                            && HexGrid.Spiral(c, 2).All(n => m.InMap(n) && m.TerritoryAt(n) == 0
                                && !m.HasBits(n, GridBits.Blocked | GridBits.Building | GridBits.Water)
                                && !m.ObjectAt(n, CellLayer.Flag).IsValid && !m.ObjectAt(n, CellLayer.Street).IsValid))), MapPos.None);
                    if (!cell.IsNone) flameId = village.PlaceBuilding(s.World.System<PlayerTable>()[0], flameType, cell).Id;
                }
                if (village.ById(flameId) is not { } flame) return;
                if (flame.Sacrifice.State == VillageSacrifice.Ordered && flame.Requests.Count > 0)
                {
                    var costs = ((SacrificeDef)registry.GetById(BaseKinds.Sacrifice, flame.Sacrifice.SacrificeDefId).Definition).Costs;
                    flame.Requests.ClearAll();
                    foreach (var cost in costs) flame.InputStock.AddEntry(cost.Good!.Entry!, cost.Amount);
                }
                if (t % 100 != 50) return;
                if (flame.Sacrifice.State == VillageSacrifice.Spent) flame.OutputStock.Clear();
                if (sacrifices.ResearchState(flame, research.OriginalId!.Value) == 3)
                    s.Submit(new OrderSacrifice(flame.Id.Value, research.OriginalId!.Value));
                else s.Submit(new StartSacrificeResearch(flame.Id.Value, research.OriginalId!.Value));
                if (flame.Sacrifice.State == VillageSacrifice.Ready)
                    s.Submit(new OrderSacrifice(flame.Id.Value, cycle[ordered++ % cycle.Length].OriginalId!.Value));
            }, fences: false);
        }
    }

    /// <summary>
    /// The campaign map C01 with its script, its cinematics finished as they start.
    /// </summary>
    public sealed class CampaignC01(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void Capture()
        {
            if (Folder is null || !MatchKit.Available) return;
            Run(output, "campaign-C01", MatchKit.BuildScripted(MatchKit.Map("C01")), 6000, _ => { }, reload: false);
        }
    }
}
