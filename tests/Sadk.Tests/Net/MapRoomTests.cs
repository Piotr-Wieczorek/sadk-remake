using System.IO.Compression;
using System.Text;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Lobby;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Net.Lobby;
using Sadk.Session.Net;
using Sadk.Tests.Mods;
using Xunit;

namespace Sadk.Tests.Net;

/// <summary>
/// Rooms on maps with mods of their own (docs/remake/map-editor.md §6.3): what a room says it needs (<see cref="RoomNeeds"/>), and the way
/// of two computers into it, each with its own maps, mods and answers (<see cref="RoomEntry"/>).
/// </summary>
[Collection("harmony")]
public sealed class MapRoomTests
{
    static readonly CommandRegistry Commands = new();
    static readonly Guid Valley = new("6f9619ff-8b86-d011-b42d-00cf4fc964ff");

    const string Source = "<Assemblies><SimulationSources>src/</SimulationSources></Assemblies>";

    /// <summary>
    /// A computer: a folder of maps, a folder of mods, the player's answers and the mod set that is loaded.
    /// </summary>
    sealed class Computer : IDisposable
    {
        readonly ModTestKit kit = new();
        readonly string[] enabled;
        ModSet? loaded;
        string mapSet = "";

        public Computer(params string[] enabled)
        {
            this.enabled = enabled;
            foreach (var id in enabled) AddMod(id, "1.0.0");
            Directory.CreateDirectory(Path.Combine(kit.Root, "assets", "maps"));
        }

        public VirtualFileSystem Vfs { get; private set; } = new();
        public MapGate Gate { get; private set; } = null!;
        public RoomEntry Entry { get; private set; } = null!;

        public void AddMod(string id, string version)
        {
            var dir = kit.Mod(id, version, Source);
            kit.File(dir, "src/Entry.cs", Code(id));
        }

        static string Code(string id) =>
            $"namespace {id};\npublic sealed class Entry : Sadk.Engine.Mods.IMod {{ public void OnLoad(Sadk.Engine.Mods.ModContext ctx) {{ }} }}\n";

        /// <summary>
        /// The map "valley" on this computer, with a mod "well" in it or without one.
        /// </summary>
        public Computer WithMap(string world = "the world", string required = "", string? well = "1.0.0", string? script = null)
        {
            using (var zip = new ZipArchive(File.Create(Path.Combine(kit.Root, "assets", "maps", "valley.sadkmap")), ZipArchiveMode.Create))
            {
                void Add(string path, string text)
                {
                    using var s = zip.CreateEntry(path).Open();
                    s.Write(Encoding.UTF8.GetBytes(text));
                }
                Add("map.xml", $"<Map name=\"valley\" id=\"{Valley}\" type=\"free\" players=\"2\"><RequiredMods>{required}</RequiredMods></Map>");
                Add("world/valley.s2m", world);
                if (well is not null)
                {
                    Add("mods/well/mod.xml", $"<Mod id=\"well\" version=\"{well}\"><Title>The well</Title>{Source}</Mod>");
                    Add("mods/well/src/Entry.cs", Code("well"));
                }
                if (script is not null) Add("script/Win.cs", script);
            }
            return this;
        }

        /// <summary>
        /// The game starts, with the player's mods.
        /// </summary>
        public Computer Start()
        {
            Vfs = new VirtualFileSystem();
            Vfs.Mount(new DirectoryLayer("maps", Path.Combine(kit.Root, "assets")));
            Gate = new MapGate(Vfs, MapConsents.Load(kit.Root)) { Installed = () => new InstalledMods(kit.Catalog(), enabled, mapSet) };
            Load(MapModSet.For(MapBrings.None, kit.Catalog(), enabled, withCode: true));
            return this;
        }

        void Load(MapModSet set)
        {
            loaded?.Unload();
            var loaders = new AssetLoaders();
            CoreLoaders.Register(loaders);
            loaded = ModSet.Load(new ModHost { Vfs = Vfs, AssetLoaders = loaders, Log = kit.Log.Add, Sources = new SourceCompiler(Path.Combine(kit.Root, "cache")) },
                LoadOrder.Resolve(set.Catalog, set.Enabled).Order);
            mapSet = set.Key;
            Entry = new RoomEntry(Vfs, Gate, MatchIdentity.Of(loaded.Simulation!, loaded.Registry));
        }

        /// <summary>
        /// What the game's host does when an overlay of rooms is opened with a map: the question with the given answer, the switch, and
        /// the overlay on the new set. False when the player stays out.
        /// </summary>
        public bool EnterRoom(string map, MapAnswer? answer)
        {
            var decision = Gate.Decide(RoomEntry.UseOf(map));
            if (decision.Step == MapStep.Ask)
            {
                Assert.True(decision.CodeRequired);
                if (answer is not { } given) return false;
                Gate.Answer(decision, given);
                decision = Gate.Decide(RoomEntry.UseOf(map));
            }
            if (decision.Step == MapStep.Switch)
            {
                Load(decision.Set);
                decision = Gate.Decide(RoomEntry.UseOf(map));
            }
            return decision.Step == MapStep.Enter;
        }

        public NetSession Host(LoopbackHub hub) =>
            NetSession.HostRoom(hub.Host(), Commands, Options("Host"), "valley", new NetGuid(Valley), maxPlayers: 2,
                needs: Entry.NeedsOf("maps/valley.sadkmap", "valley", new NetGuid(Valley)));

        public NetSession Join(LoopbackHub hub) => NetSession.Join(hub.Join(), Commands, Options("Guest"));

        NetSessionOptions Options(string name) => new()
        {
            Name = name, ContentHash = Entry.ContentHash, PingSeconds = null, FindMap = guid => MatchMaps.FindByGuid(Vfs, guid.Value)?.Name,
        };

        public void Dispose()
        {
            loaded?.Unload();
            kit.Dispose();
        }
    }

    static void PumpUntil(Func<bool> condition, params NetSession[] sessions)
    {
        for (int i = 0; i < 200 && !condition(); i++)
            foreach (var s in sessions) s.Pump();
        Assert.True(condition());
    }

    [Fact]
    public void WhatARoomNeedsGoesThroughEveryPlaceThatSaysIt()
    {
        var needs = new RoomNeeds
        {
            MapName = "valley", MapGuid = new NetGuid(Valley), MapHash = "0123456789abcdef", RunsCode = true, ContentHash = unchecked((int)0x89abcdef), Engine = "0.3.0",
            Mods = new[] { ("trees", "1.2.0", "00112233445566aa"), ("well", "2.0.0-beta.1", "ffeeddccbbaa9988") },
        };
        void Same(RoomNeeds? read)
        {
            Assert.NotNull(read);
            Assert.Equal(needs.Mods, read.Mods);
            Assert.Equal(needs with { Mods = read.Mods }, read);
        }
        Same(RoomNeeds.Parse(needs.ToText(), "valley"));
        Assert.True(needs.IsMap("0123456789abcdef0123"));
        Assert.False(needs.IsMap("f123456789abcdef0123"));
        foreach (var bad in new[] { null, "", "Someone", "2,x", "1,nonsense,a,0,0,0", needs.ToText() + ",no mod" }) Assert.Null(RoomNeeds.Parse(bad));

        // the lists: the LAN's record and the lobby's description, beside the players' names
        using var host = NetSession.HostRoom(new LoopbackHub().Host(), Commands, new NetSessionOptions { Name = "Host", PingSeconds = null }, "valley", new NetGuid(Valley), 2, needs: needs);
        var record = Sadk.Net.Lan.LanGameInfo.Deserialize(LanAnnouncement.InfoOf(host.Description, 5479).Serialize());
        Same(LanAnnouncement.NeedsOf(record));
        var listed = new LobbyGameInfo { MapName = "valley" };
        Assert.True(listed.TryParseDescription(LobbyRooms.Description(host.Description)));
        Same(LobbyRooms.NeedsOf(listed));
        Assert.Equal(new[] { "Host" }, listed.PlayerNames);
        var older = new LobbyGameInfo();
        Assert.True(older.TryParseDescription("34688|2|1|0|0|Someone|Else"));
        Assert.Null(LobbyRooms.NeedsOf(older));
        Assert.Equal(new[] { "Someone", "Else" }, older.PlayerNames);

        // an entry has little room: the first mods, and a word that there are more
        var many = needs with { Mods = Enumerable.Range(0, 60).Select(i => ($"a.rather.long.mod.name.{i}", "1.0.0", "00112233445566aa")).ToList() };
        var text = many.ToText(RoomNeeds.EntryLength);
        Assert.InRange(text.Length, 500, RoomNeeds.EntryLength);
        var cut = RoomNeeds.Parse(text)!;
        Assert.True(cut.Cut);
        Assert.Equal(many.Mods.Take(cut.Mods.Count), cut.Mods);
        Assert.Empty(cut.Differences(many));   // what was cut is not taken for a difference
    }

    [Fact]
    public void TheModsThatDifferAreNamedOnBothSides()
    {
        static RoomNeeds Of(params (string, string, string)[] mods) => new() { Mods = mods };
        var host = Of(("both", "1.0.0", "a"), ("files", "1.0.0", "a"), ("version", "1.0.0", "a"), ("host", "1.0.0", "a"));
        var own = Of(("both", "1.0.0", "a"), ("files", "1.0.0", "b"), ("version", "2.0.0", "c"), ("own", "3.0.0", "d"));
        Assert.Equal(new[] { new ModDifference("files", "1.0.0", "1.0.0"), new("version", "1.0.0", "2.0.0"), new("host", "1.0.0", null), new("own", null, "3.0.0") },
            host.Differences(own));
    }

    [Fact]
    public void TwoComputersMeetInARoomWhoseMapBringsItsMod()
    {
        using var first = new Computer().WithMap().Start();
        using var second = new Computer().WithMap().Start();

        // the host: the map's set first, its code allowed
        Assert.Equal(RoomStep.Enter, first.Entry.Host("maps/valley.sadkmap").Step);
        Assert.True(first.EnterRoom("maps/valley.sadkmap", MapAnswer.Allow));
        Assert.Equal(RoomStep.Go, first.Entry.Host("maps/valley.sadkmap").Step);
        Assert.True(first.Entry.HoldsMapSet);
        var hub = new LoopbackHub();
        using var host = first.Host(hub);
        Assert.Equal("well", Assert.Single(host.Description.Needs!.Mods).Id);
        Assert.True(host.Description.Needs.RunsCode);

        // a player who goes straight there (Join with IP) is refused, and told what the room needs
        using (var early = second.Join(hub))
        {
            PumpUntil(() => early.Failure is not null, host, early);
            Assert.Equal(NetSession.ChecksumMismatch, early.Failure);
            var verdict = second.Entry.Join(early.RefusedNeeds!);
            Assert.Equal((RoomStep.Enter, "maps/valley.sadkmap"), (verdict.Step, verdict.Map));
        }
        // who declines the code stays out, and is asked again; "without" is no way in
        Assert.False(second.EnterRoom("maps/valley.sadkmap", null));
        Assert.False(second.EnterRoom("maps/valley.sadkmap", MapAnswer.Without));
        Assert.Equal(MapStep.Ask, second.Gate.Peek(RoomEntry.UseOf("maps/valley.sadkmap")).Step);

        Assert.True(second.EnterRoom("maps/valley.sadkmap", MapAnswer.Allow));
        using var guest = second.Join(hub);
        PumpUntil(() => guest.LocalSlot == 1, host, guest);
        Assert.Null(guest.Failure);
        Assert.Equal(RoomStep.Go, second.Entry.Join(guest.Description.Needs!).Step);

        // the host goes on to a map with other mods: the players are told
        host.CloseRoom("!core.game.room.reopens");
        PumpUntil(() => guest.State == NetSessionState.None, guest);
        Assert.Equal("!core.game.room.reopens", guest.Failure);
    }

    [Fact]
    public void APlayerIsToldWhatIsMissing()
    {
        using var first = new Computer().WithMap().Start();
        Assert.True(first.EnterRoom("maps/valley.sadkmap", MapAnswer.Allow));
        var needs = first.Entry.NeedsOf("maps/valley.sadkmap", "valley", new NetGuid(Valley));

        void Refused(Computer computer, string key, RoomNeeds? of = null)
        {
            var verdict = computer.Entry.Join(of ?? needs);
            Assert.Equal(RoomStep.Refuse, verdict.Step);
            Assert.Contains(key, verdict.Text, StringComparison.Ordinal);
        }
        using (var without = new Computer().Start()) Refused(without, "!core.game.room.nomapmods");
        using (var other = new Computer().WithMap("another world").Start()) Refused(other, "!core.game.room.othermap");
        using (var lacking = new Computer().WithMap(required: "<Mod id=\"trees\" version=\"^1.0\"/>").Start()) Refused(lacking, "!engine.map.missing.notinstalled");

        // the right map, and a mod of the player's own that the host does not have
        using (var more = new Computer("flowers").WithMap().Start())
        {
            Assert.Equal(RoomStep.Enter, more.Entry.Join(needs).Step);
            Assert.True(more.EnterRoom("maps/valley.sadkmap", MapAnswer.Allow));
            Refused(more, "!core.game.room.othermods");
            Assert.Equal(new ModDifference("flowers", null, "1.0.0"), Assert.Single(needs.Differences(more.Entry.Own)));
        }
        // the same mods in another build of the game
        Refused(first, "!core.game.room.otherbuild", needs with { ContentHash = needs.ContentHash + 1 });
        Refused(first, "!core.game.room.otherengine", needs with { ContentHash = needs.ContentHash + 1, Engine = "9.9.9" });
    }

    [Fact]
    public void AScriptAloneNeedsThePlayersWordToo()
    {
        using var first = new Computer().WithMap(well: null, script: "class Win { }").Start();
        Assert.True(first.EnterRoom("maps/valley.sadkmap", MapAnswer.Allow));
        Assert.False(first.Entry.HoldsMapSet);
        var needs = first.Entry.NeedsOf("maps/valley.sadkmap", "valley", new NetGuid(Valley));
        Assert.True(needs.RunsCode);
        using var second = new Computer().WithMap(well: null, script: "class Win { }").Start();
        Assert.Equal(RoomStep.Enter, second.Entry.Join(needs).Step);   // the same set, and still not without asking
        Assert.True(second.EnterRoom("maps/valley.sadkmap", MapAnswer.Allow));
        Assert.Equal(RoomStep.Go, second.Entry.Join(needs).Step);
        using var changed = new Computer().WithMap(well: null, script: "class Lose { }").Start();
        Assert.Contains("!core.game.room.othermap", changed.Entry.Join(needs).Text, StringComparison.Ordinal);
    }

    [Fact]
    public void ARoomOpensOnAMapThatAsksForNothingAndOffersThePlayersOwn()
    {
        using var computer = new Computer().WithMap().Start();
        var own = new FreeGameMap("maps/valley.sadkmap", "valley", "valley", 2, 64, 64) { Added = true };
        var shipped = new FreeGameMap("maps/MP_2P_steinfjord.sadkmap", "MP_2P_steinfjord", "Steinfjord", 2, 64, 64);
        Assert.Equal(shipped, computer.Entry.FirstMap(new[] { own, shipped }));
        Assert.Equal(own, computer.Entry.FirstMap(new[] { own }));
        Assert.True(LobbySelectMapDialog.Offered(own));
        Assert.False(LobbySelectMapDialog.Offered(own with { Players = 1 }));
        Assert.True(LobbySelectMapDialog.Offered(shipped));
        Assert.False(LobbySelectMapDialog.Offered(own with { Added = false }));
    }

    sealed class Kept : IDisposable
    {
        public bool Gone { get; private set; }
        public void Dispose() => Gone = true;
    }

    [Fact]
    public void WhatTheNextSetDoesNotTakeIsDisposed()
    {
        var handover = new SetHandover();
        var (taken, left, replaced) = (new Kept(), new Kept(), new Kept());
        handover.Put("lobby", replaced);
        handover.Put("lobby", taken);
        handover.Put("lan", left);
        Assert.True(replaced.Gone);
        Assert.Null(handover.Take<string>("lobby"));
        Assert.Same(taken, handover.Take<Kept>("lobby"));
        Assert.Null(handover.Take<Kept>("lobby"));
        handover.Clear();
        Assert.Equal((false, true), (taken.Gone, left.Gone));
    }
}
