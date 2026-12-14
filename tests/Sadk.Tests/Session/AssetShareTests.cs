using System.Net;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Session;

/// <summary>
/// Assetshare (docs/remake/multiplayer.md §4): a host sends the room's map and the mods of its match set on the file channel, chunked,
/// compressed and resumable; the player keeps them apart from its own and loads the host's set.
/// </summary>
public sealed class AssetShareTests : IDisposable
{
    readonly ModTestKit kit = new();
    string Parts => Path.Combine(kit.Root, "parts");

    public void Dispose() => kit.Dispose();

    static IPEndPoint Loopback(int port) => new(IPAddress.Loopback, port);

    // a host's link and its server, pumped by the caller with the fetch
    sealed class Host : IDisposable
    {
        public readonly UdpLink Link;
        public readonly LinkFiles Files;
        public readonly AssetServer Server;

        public Host(Func<AssetRequest, AssetReply> provider, UdpNodeOptions? options = null, int window = 16)
        {
            Link = UdpLink.Listen(IPAddress.Loopback, 0, options);
            Files = new LinkFiles(Link);
            Server = new AssetServer(Files, provider) { Window = window };
        }

        public void Pump() => Server.Pump();

        public void Dispose() => Files.Dispose();
    }

    static void Run(Host host, RoomFetch fetch, Func<bool>? until = null, int timeoutMs = 30_000)
    {
        var deadline = DateTime.UtcNow.AddMilliseconds(timeoutMs);
        while (!fetch.Done && (until is null || !until()) && DateTime.UtcNow < deadline)
        {
            host.Pump();
            fetch.Pump();
            Thread.Sleep(1);
        }
        Assert.True(fetch.Done || until?.Invoke() == true, "the fetch did not end in time");
    }

    static byte[] Noise(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    [Fact]
    public void AssetsArriveWholeOverALossyLinkAndARefusalSaysWhy()
    {
        // half noise, half text: the packing has something to do, and the check something to catch
        var map = Noise(150_000, 1).Concat(System.Text.Encoding.UTF8.GetBytes(string.Concat(Enumerable.Repeat("valley ", 40_000)))).ToArray();
        var lossy = new UdpNodeOptions { LossPercent = 10, LossSeed = 3 };
        using var host = new Host(r => r.Key == "aa" ? new AssetReply(map, "valley") : AssetReply.Refuse(AssetRefusal.Of(AssetRefusal.Forbidden, "rope 1.0.0")), lossy);
        var wanted = new[] { new AssetRequest(SharedAsset.Map, "aa", "", "1234"), new AssetRequest(SharedAsset.Mod, "rope", "1.0.0", "5678") };
        using var fetch = new RoomFetch(UdpLink.Connect(Loopback(host.Link.Port), options: lossy), wanted, Parts);
        Run(host, fetch);

        Assert.Equal(2, fetch.Results.Count);
        Assert.Equal(map, fetch.Results[0].Bytes);
        Assert.Equal("valley", fetch.Results[0].Name);
        Assert.Null(fetch.Results[1].Bytes);
        var (key, args) = AssetRefusal.Parse(fetch.Failure!);
        Assert.Equal(AssetRefusal.Forbidden, key);
        Assert.Equal(new[] { "rope 1.0.0" }, args);
        // what came whole leaves no part behind
        Assert.Empty(Directory.Exists(Parts) ? Directory.GetFiles(Parts) : []);
        Assert.Contains(host.Server.Log, l => l.Contains("valley") && l.Contains("packed"));
    }

    [Fact]
    public void ABrokenTransferGoesOnWhereItStopped()
    {
        var asset = Noise(1_500_000, 2);
        using var host = new Host(_ => new AssetReply(asset, "big"), window: 4);
        var wanted = new[] { new AssetRequest(SharedAsset.Map, "bb", "", "9") };
        using (var first = new RoomFetch(UdpLink.Connect(Loopback(host.Link.Port)), wanted, Parts))
            Run(host, first, until: () => first.Progress is { Got: > 400_000 });
        var part = Assert.Single(Directory.GetFiles(Parts, "*.part"));
        long kept = new FileInfo(part).Length;
        Assert.InRange(kept, 400_000, asset.Length - 1);

        using var second = new RoomFetch(UdpLink.Connect(Loopback(host.Link.Port)), wanted, Parts);
        Run(host, second);
        Assert.Null(second.Failure);
        Assert.Equal(asset, Assert.Single(second.Results).Bytes);
        Assert.Contains(host.Server.Log, l => l.Contains($"from {kept}"));
        Assert.Empty(Directory.GetFiles(Parts));
    }

    [Fact]
    public void APartOfAnotherPackingStartsAgain()
    {
        var before = Noise(600_000, 4);
        var after = Noise(600_000, 5);
        var current = before;
        using var host = new Host(_ => new AssetReply(current, "map"), window: 4);
        var wanted = new[] { new AssetRequest(SharedAsset.Map, "cc", "", "1") };
        using (var first = new RoomFetch(UdpLink.Connect(Loopback(host.Link.Port)), wanted, Parts))
            Run(host, first, until: () => first.Progress is { Got: > 100_000 });

        // the host's copy changed in between: a new server packs it anew, and the player's part is of the old packing
        current = after;
        using var host2 = new Host(_ => new AssetReply(current, "map"));
        using var second = new RoomFetch(UdpLink.Connect(Loopback(host2.Link.Port)), wanted, Parts);
        Run(host2, second);
        Assert.Equal(after, Assert.Single(second.Results).Bytes);
    }

    // a mod with data that reaches the simulation, and one its author keeps to themselves
    (ModCatalog Catalog, RoomNeeds Needs) Mods()
    {
        var herbs = kit.Mod("herbs", "1.2.0");
        kit.File(herbs, "scripts/herbs.lua", "return {}");
        kit.File(herbs, "assets/textures/leaf.png", "leaf");
        var rope = kit.Mod("rope", "1.0.0", "<Transfer>forbidden</Transfer>");
        kit.File(rope, "scripts/rope.lua", "return {}");
        var catalog = kit.Catalog();
        string Hash(string id) => catalog.Find(id)!.ContentHash[..16];
        var needs = new RoomNeeds { Mods = new[] { ("herbs", "1.2.0", Hash("herbs")), ("rope", "1.0.0", Hash("rope")) } };
        return (catalog, needs);
    }

    [Fact]
    public void AModArrivesAsTheSameModAndAForbiddenOneIsNotSent()
    {
        var (catalog, needs) = Mods();
        using var vfs = new VirtualFileSystem();
        var assets = new RoomAssets(vfs, () => needs, () => catalog.Mods);
        var herbs = catalog.Find("herbs")!;

        var reply = assets.Provide(new AssetRequest(SharedAsset.Mod, "herbs", "1.2.0", herbs.ContentHash[..16]));
        Assert.Equal("herbs 1.2.0", reply.Name);
        var other = Path.Combine(kit.Root, "other-mods");
        var folder = ReceivedAssets.StoreMod(reply.Bytes!, "herbs", "1.2.0", herbs.ContentHash, ReceivedAssets.ModsFolder(other));
        Assert.Equal(Path.Combine(other, "received", $"herbs-1.2.0-{herbs.ContentHash[..16]}"), folder);
        var received = ModCatalog.Scan(Array.Empty<ModSource>(), other, Array.Empty<string>()).Mods.Single();
        Assert.Equal((ModOrigin.Received, herbs.ContentHash), (received.Origin, received.ContentHash));
        Assert.True(File.Exists(Path.Combine(folder, "assets", "textures", "leaf.png")));

        var rope = catalog.Find("rope")!;
        Assert.Equal(AssetRefusal.Forbidden, AssetRefusal.Parse(assets.Provide(new AssetRequest(SharedAsset.Mod, "rope", "1.0.0", rope.ContentHash[..16])).Refusal!).Key);
        // what the room does not play with is not sent, nor another build of what it does
        Assert.Equal(AssetRefusal.NotRoom, AssetRefusal.Parse(assets.Provide(new AssetRequest(SharedAsset.Mod, "herbs", "1.2.0", "0000000000000000")).Refusal!).Key);
        Assert.Equal(AssetRefusal.NotRoom, AssetRefusal.Parse(assets.Provide(new AssetRequest(SharedAsset.Mod, "mill", "1.0.0", "")).Refusal!).Key);
        Assert.Equal(AssetRefusal.NotRoom, AssetRefusal.Parse(new RoomAssets(vfs, () => null, () => catalog.Mods)
            .Provide(new AssetRequest(SharedAsset.Mod, "herbs", "1.2.0", herbs.ContentHash[..16])).Refusal!).Key);
    }

    [Fact]
    public void AModThatIsNoModOfTheNameOrLeavesItsFolderIsNotKept()
    {
        var (catalog, _) = Mods();
        var zip = ModPack.Pack(catalog.Find("herbs")!);
        var received = Path.Combine(kit.Root, "received");
        Assert.Throws<InvalidDataException>(() => ReceivedAssets.StoreMod(zip, "rope", "1.2.0", "ab", received));
        Assert.Throws<InvalidDataException>(() => ReceivedAssets.StoreMod(zip, "herbs", "1.3.0", "ab", received));
        using var ms = new MemoryStream();
        using (var bad = new System.IO.Compression.ZipArchive(ms, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var s = new StreamWriter(bad.CreateEntry("mod.xml").Open())) s.Write("<Mod id=\"herbs\" version=\"1.2.0\"/>");
            using (var s = new StreamWriter(bad.CreateEntry("../../evil.txt").Open())) s.Write("x");
        }
        Assert.Throws<InvalidDataException>(() => ReceivedAssets.StoreMod(ms.ToArray(), "herbs", "1.2.0", "ab", received));
        Assert.False(File.Exists(Path.Combine(kit.Root, "evil.txt")));
        Assert.Empty(Directory.Exists(received) ? Directory.GetFileSystemEntries(received) : []);
    }

    [Fact]
    public void ARoomsSetIsTheHostsWithWhatWasReceivedAndWithoutThePlayersOwnSimulationMods()
    {
        var (catalog, needs) = Mods();
        var herbs = catalog.Find("herbs")!;
        // the player has its own simulation mod and a client mod; herbs only as received from a host, in the host's build
        var mine = kit.Mod("mine");
        kit.File(mine, "scripts/mine.lua", "return {}");
        kit.Mod("hud");
        var zip = ModPack.Pack(herbs);
        Directory.Delete(herbs.Location, true);
        ReceivedAssets.StoreMod(zip, "herbs", "1.2.0", herbs.ContentHash, ReceivedAssets.ModsFolder(kit.ModsFolder));
        var player = kit.Catalog();
        var room = new RoomMods(needs.Mods.Where(m => m.Id == "herbs").ToList());

        var set = MapModSet.For(MapBrings.None, player, new[] { "mine", "hud" }, withCode: true, room);
        Assert.False(set.Problems.HasErrors, string.Join("; ", set.Problems));
        Assert.Equal(new[] { "hud", "herbs" }, set.Enabled);
        Assert.Equal(ModOrigin.Received, set.Catalog.Find("herbs")!.Origin);
        Assert.Contains("-mine", set.Key);
        // the same room's set again is the same set: the gate does not switch twice
        Assert.Equal(set.Key, MapModSet.For(MapBrings.None, player, new[] { "mine", "hud" }, withCode: true, room).Key);

        // a mod of the host's that is here in no build of its is fetched
        var mill = ("mill", "2.0.0", "00112233aabbccdd");
        var missing = MapModSet.For(MapBrings.None, player, new[] { "hud" }, withCode: true, new RoomMods(needs.Mods.Append(mill).ToList()));
        var lacking = Assert.Single(missing.Missing);
        Assert.Equal(("mill", MissingReason.FromHost, "00112233aabbccdd"), (lacking.Need.Id, lacking.Reason, lacking.Need.ContentHash));
        Assert.True(missing.Problems.HasErrors);

        // a host's list cut short leaves the player's own mods in
        Assert.Contains("mine", MapModSet.For(MapBrings.None, player, new[] { "mine" }, withCode: true, room with { Whole = false }).Enabled);
    }

    [Fact]
    public void AHostSendsTheRoomsMapAndThePlayerFindsItBesideItsOwnCopy()
    {
        if (!MatchKit.Available) return;
        var vfs = MatchKit.Vfs;
        var mapRef = MatchKit.Map("MP_2P_steinfjord").Ref;
        var found = MatchMaps.FindByGuid(vfs, GuidOf(vfs, mapRef.Path))!;
        var guid = GuidOf(vfs, mapRef.Path);
        var needs = new RoomNeeds { MapName = found.Name, MapGuid = new NetGuid(guid), MapHash = mapRef.ContentHash[..16] };
        var assets = new RoomAssets(vfs, () => needs, () => Array.Empty<ModSource>());

        var reply = assets.Provide(new AssetRequest(SharedAsset.Map, guid.ToString("N"), "", needs.MapHash));
        Assert.Equal(vfs.ReadAllBytes(MatchMaps.Find(vfs, mapRef.Path)!), reply.Bytes);
        Assert.Equal(AssetRefusal.NotRoom, AssetRefusal.Parse(assets.Provide(new AssetRequest(SharedAsset.Map, Guid.NewGuid().ToString("N"), "", needs.MapHash)).Refusal!).Key);

        // kept in the received maps, it is found by the room's GUID and hash in a file system of its own
        var folder = Path.Combine(kit.Root, "maps-received");
        var path = ReceivedAssets.StoreMap(reply.Bytes!, reply.Name, mapRef.ContentHash, folder);
        Assert.StartsWith(ReceivedAssets.MapsPrefix, path);
        using var player = new VirtualFileSystem();
        ReceivedAssets.MountMaps(player, folder);
        Assert.Equal(path, MatchMaps.FindByGuid(player, guid, needs.MapHash)!.Path);
        Assert.Equal(mapRef.ContentHash, MatchMaps.HashOf(player, path));
        Assert.Null(MatchMaps.FindByGuid(player, guid, "ffffffffffffffff"));
    }

    static Guid GuidOf(VirtualFileSystem vfs, string path)
    {
        using var package = MapPackage.Open(vfs, MatchMaps.Find(vfs, path)!);
        return Guid.Parse((string)package.Manifest.Root!.Attribute("id")!);
    }
}
