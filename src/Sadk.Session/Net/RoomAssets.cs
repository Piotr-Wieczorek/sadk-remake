using System.Net;
using Sadk.Engine.Assets;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Sadk.Session.Net;

/// <summary>
/// Why a host does not send an asset (docs/remake/multiplayer.md §4): a text key of core.game's table, with its arguments after tabs.
/// </summary>
public static class AssetRefusal
{
    /// <summary>
    /// The asset is not the room's: not its map, not a mod of its match set, or the room is closed.
    /// </summary>
    public const string NotRoom = "!core.game.share.notroom";

    /// <summary>
    /// The mod's author does not want it passed on (<c>&lt;Transfer&gt;forbidden&lt;/Transfer&gt;</c>, mods.md §2); the argument is the
    /// mod's id and version.
    /// </summary>
    public const string Forbidden = "!core.game.share.forbidden";

    /// <summary>
    /// The key and its arguments as one text.
    /// </summary>
    public static string Of(string key, params string[] args) => string.Join('\t', args.Prepend(key));

    /// <summary>
    /// The key and the arguments of a refusal; a text that is no key comes back as it is, without arguments.
    /// </summary>
    public static (string Key, string[] Args) Parse(string refusal)
    {
        var parts = refusal.Split('\t');
        return (parts[0], parts[1..]);
    }
}

/// <summary>
/// What a room's host sends of its own (docs/remake/multiplayer.md §4): the room's map package as it lies in the file system, and the
/// mods of the room's match set as the zip <see cref="ModPack.Pack"/> makes; nothing else, so a peer cannot read other files of the
/// host. The room's needs are asked at each request, since the host may change the map while the room is open.
/// </summary>
/// <param name="vfs">the host's file system, with its received maps</param>
/// <param name="needs">what the room needs now (<see cref="NetSession.Description"/>'s <see cref="SessionDescription.Needs"/>); null for a
/// closed room</param>
/// <param name="mods">the mods of the loaded set</param>
public sealed class RoomAssets(VirtualFileSystem vfs, Func<RoomNeeds?> needs, Func<IEnumerable<ModSource>> mods)
{
    /// <summary>
    /// The answer to a request (<see cref="AssetServer"/>'s provider).
    /// </summary>
    public AssetReply Provide(AssetRequest request)
    {
        if (needs() is not { } room) return AssetReply.Refuse(AssetRefusal.Of(AssetRefusal.NotRoom, request.ToString()));
        switch (request.Kind)
        {
            case SharedAsset.Map:
                if (!Guid.TryParseExact(request.Key, "N", out var guid) || guid != room.MapGuid.Value || request.Hash != room.MapHash
                    || MatchMaps.FindByGuid(vfs, guid, request.Hash) is not { } map || MatchMaps.Find(vfs, map.Path) is not { } entry)
                    break;
                return new AssetReply(vfs.ReadAllBytes(entry), map.Name);
            case SharedAsset.Mod:
                if (!room.Mods.Any(m => m.Id == request.Key && m.Version == request.Version && m.Hash == request.Hash)) break;
                if (mods().FirstOrDefault(m => m.Id == request.Key && m.Manifest.Version.ToString() == request.Version) is not { Origin: not ModOrigin.BuiltIn } source)
                    break;
                if (string.Equals(source.Manifest.Transfer, "forbidden", StringComparison.OrdinalIgnoreCase))
                    return AssetReply.Refuse(AssetRefusal.Of(AssetRefusal.Forbidden, $"{source.Id} {source.Manifest.Version}"));
                return new AssetReply(ModPack.Pack(source), $"{source.Id} {source.Manifest.Version}");
        }
        return AssetReply.Refuse(AssetRefusal.Of(AssetRefusal.NotRoom, request.ToString()));
    }
}

/// <summary>
/// A player's fetch of what a room needs from its host before it joins (docs/remake/multiplayer.md §4): a connection of its own to the
/// host's game port (the join waits until the assets are here, since the join hash covers them), the requests on its file channel
/// (<see cref="AssetFetcher"/>), then the assets kept (<see cref="Store"/>). The map comes first, then the mods the set still lacks with
/// it, each fetch one round. Pump it once per frame.
/// <para>
/// The connection is a link of the kind the room is joined on, any that carries <see cref="NetChannel.File"/>: the LAN's rooms open it
/// by name (<see cref="NetLinks.Udp"/>, the engine's UDP link or a mod's in its place), the headless runner the one of
/// <c>--transport</c>, the lobby's rooms the connection ladder (<see cref="LadderLink"/>, the UDP link's only).
/// </para>
/// </summary>
public sealed class RoomFetch : IDisposable
{
    readonly LinkFiles files;
    readonly AssetFetcher fetcher;
    readonly IReadOnlyList<AssetRequest> wanted;
    bool asked;

    /// <param name="link">a link to the host, connecting</param>
    /// <param name="wanted">what to fetch</param>
    /// <param name="partFolder">where unfinished transfers are kept for the next attempt</param>
    public RoomFetch(INetLink link, IReadOnlyList<AssetRequest> wanted, string partFolder)
    {
        files = new LinkFiles(link);
        fetcher = new AssetFetcher(files);
        this.wanted = wanted;
        PartFolder = partFolder;
    }

    /// <summary>
    /// A fetch over a connection of its own on the engine's UDP link (<see cref="UdpLink"/>); a room on another link fetches over that
    /// one (<see cref="RoomFetch(INetLink, IReadOnlyList{AssetRequest}, string)"/>).
    /// </summary>
    public static RoomFetch Connect(IPEndPoint host, LinkPath path, IReadOnlyList<AssetRequest> wanted, string partFolder, UdpNodeOptions? options = null) =>
        new(UdpLink.Connect(host, new UdpHello(path), options), wanted, partFolder);

    /// <summary>
    /// <c>&lt;user data&gt;/received-parts</c>: the unfinished transfers.
    /// </summary>
    public static string DefaultPartFolder => Path.Combine(Sadk.Engine.UserData.Root, "received-parts");

    public string PartFolder { get; }

    /// <summary>
    /// Every asset came in or failed; <see cref="Failure"/> says whether all came.
    /// </summary>
    public bool Done { get; private set; }

    /// <summary>
    /// Why the fetch failed: the first refusal or the connection's end; null while it runs and when everything came.
    /// </summary>
    public string? Failure { get; private set; }

    /// <summary>
    /// What came in, in the order asked.
    /// </summary>
    public IReadOnlyList<AssetResult> Results => fetcher.Results;

    /// <summary>
    /// The asset under way and how far it got.
    /// </summary>
    public (string Name, long Got, long Total)? Progress => fetcher.Progress;

    public void Pump()
    {
        if (Done) return;
        files.Pump();
        if (files.Connected && !asked)
        {
            asked = true;
            foreach (var w in wanted) fetcher.Fetch(w, Path.Combine(PartFolder, PartName(w)));
        }
        if (asked) fetcher.Pump();
        if (files.Ended is { } ended && !fetcher.Finished) fetcher.Fail(ended);
        if (asked && fetcher.Finished || files.Ended is not null)
        {
            Done = true;
            Failure = fetcher.Results.FirstOrDefault(r => r.Refusal is not null)?.Refusal
                      ?? (fetcher.Results.Count < wanted.Count ? files.Ended ?? "the connection ended" : null);
            files.Dispose();
        }
    }

    /// <summary>
    /// What a player fetches for a room (docs/remake/multiplayer.md §4): the room's map when no package of its GUID has its content hash;
    /// with the map there, the mods of the host's set it lacks in the host's version and build (<see cref="MissingReason.FromHost"/>)
    /// besides the map's own copies. Empty when nothing is missing or the room says too little (a host of an earlier build).
    /// </summary>
    /// <param name="needs">what the room needs</param>
    /// <param name="vfs">the player's file system, with its received maps</param>
    /// <param name="installed">the player's mods</param>
    public static IReadOnlyList<AssetRequest> Wanted(RoomNeeds needs, VirtualFileSystem vfs, InstalledMods installed)
    {
        if (needs.MapGuid.Value == Guid.Empty) return Array.Empty<AssetRequest>();
        if (MatchMaps.FindByGuid(vfs, needs.MapGuid.Value, needs.MapHash) is not { } map)
            return new[] { new AssetRequest(SharedAsset.Map, needs.MapGuid.Value.ToString("N"), "", needs.MapHash) };
        var set = MapModSet.For(MapBrings.Of(vfs, map.Path), installed.Catalog, installed.Enabled, withCode: true, RoomModsOf(needs));
        return set.Missing.Where(m => m.Reason == MissingReason.FromHost)
            .Select(m => new AssetRequest(SharedAsset.Mod, m.Need.Id, needs.Mods.First(h => h.Id == m.Need.Id).Version, m.Need.ContentHash))
            .ToList();
    }

    /// <summary>
    /// The host's mods of a room as the player's set takes them (<see cref="MapUse.Room"/>).
    /// </summary>
    public static RoomMods RoomModsOf(RoomNeeds needs) => new(needs.Mods, Whole: !needs.Cut);

    static string PartName(AssetRequest r)
    {
        var name = $"{r.Kind}-{r.Key}-{r.Version}-{r.Hash}".ToLowerInvariant();
        return new string(name.Select(c => char.IsLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '_').ToArray()) + ".part";
    }

    /// <summary>
    /// Keeps what came in (<see cref="ReceivedAssets"/>): each map in the received maps, each mod unpacked below
    /// <paramref name="modsFolder"/>'s <c>received/</c>. Returns a line per asset for the log.
    /// </summary>
    /// <param name="modsFolder">the game folder's <c>mods/</c></param>
    /// <param name="mapsFolder">the received maps' folder; <see cref="ReceivedAssets.MapsFolder"/> without one</param>
    /// <exception cref="InvalidDataException">a mod's zip is no mod of the id and version asked for</exception>
    public IReadOnlyList<string> Store(string modsFolder, string? mapsFolder = null)
    {
        var lines = new List<string>();
        foreach (var r in fetcher.Results)
        {
            if (r.Bytes is not { } bytes) continue;
            if (r.Request.Kind == SharedAsset.Map)
                lines.Add($"map {r.Name}: {ReceivedAssets.StoreMap(bytes, r.Name, r.Request.Hash, mapsFolder)}");
            else
                lines.Add($"mod {r.Name}: {ReceivedAssets.StoreMod(bytes, r.Request.Key, r.Request.Version, r.Request.Hash, ReceivedAssets.ModsFolder(modsFolder))}");
        }
        return lines;
    }

    /// <summary>
    /// Ends the fetch: the asset under way keeps its part for the next attempt.
    /// </summary>
    public void Dispose()
    {
        if (!fetcher.Finished) fetcher.Fail("the fetch was given up");
        files.Dispose();
    }
}
