using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Formats.Map;
using Sadk.Session.Net;
using Sadk.Tests.Lua;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Formats;

/// <summary>
/// Bytes from others (maps from another player or a download, saves, assetshare's messages) are read without trust: a damaged
/// copy, truncated or with bytes flipped or overwritten by a huge count, reads or ends in <see cref="InvalidDataException"/> or
/// <see cref="SaveFormatException"/>, and allocates within a bound of its own size before it does (code-review theme T07).
/// </summary>
public sealed class UntrustedBytesTests
{
    // what one damaged copy may allocate while it is read: a multiple of its size and a fixed allowance
    static long Bound(int length) => 24L * length + (64L << 20);

    /// <summary>
    /// The damaged copies of <paramref name="original"/>: truncations, single flipped bytes, and 32-bit fields overwritten with
    /// the largest values (the counts and sizes an attacker writes), at positions from a fixed seed.
    /// </summary>
    static IEnumerable<(string What, byte[] Bytes)> Damaged(byte[] original, int seed, int each)
    {
        var rng = new Random(seed);
        for (int i = 0; i < each; i++)
        {
            int cut = rng.Next(original.Length);
            yield return ($"cut at {cut}", original[..cut]);
        }
        for (int i = 0; i < each; i++)
        {
            int at = rng.Next(original.Length);
            var b = (byte[])original.Clone();
            b[at] ^= (byte)rng.Next(1, 256);
            yield return ($"byte {at} flipped", b);
        }
        uint[] huge = { 0x7fffffff, 0xffffffff, 0x40000000, 0x00ffffff };
        for (int i = 0; i < each; i++)
        {
            int at = rng.Next(Math.Max(1, original.Length - 4));
            var b = (byte[])original.Clone();
            BitConverter.TryWriteBytes(b.AsSpan(at), huge[i % huge.Length]);
            yield return ($"{huge[i % huge.Length]:x8} written at {at}", b);
        }
    }

    // reads every damaged copy; what fails is a thrown type other than the expected ones, or an allocation beyond the bound
    static List<string> ReadAll(byte[] original, int seed, int each, Action<byte[]> read, params Type[] expected)
    {
        var failures = new List<string>();
        foreach (var (what, bytes) in Damaged(original, seed, each))
        {
            long before = GC.GetAllocatedBytesForCurrentThread();
            try { read(bytes); }
            catch (Exception e) when (expected.Any(t => t.IsInstanceOfType(e))) { }
            catch (Exception e) { failures.Add($"{what}: {e.GetType().Name}: {e.Message}"); }
            long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            if (allocated > Bound(bytes.Length)) failures.Add($"{what}: {allocated} bytes allocated for {bytes.Length}");
        }
        return failures;
    }

    [InstallationFact]
    public void ADamagedShippedMapReadsOrIsRefused()
    {
        var path = Path.Combine(InstallationFactAttribute.Root, "data", "game", "maps", "Freegamemaps", "MP_2P_steinfjord.s2m");
        var bytes = SadkContainer.ReadFile(path);
        S2mReader.Parse(bytes, _ => false);
        var failures = ReadAll(bytes, 7, 40, b => S2mReader.Parse(b, _ => false), typeof(InvalidDataException));
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void ADamagedSaveLoadsOrIsRefused()
    {
        if (!MatchKit.Available) return;
        var catalog = MatchKit.Catalog();
        var map = MatchKit.Map("MP_2P_steinfjord");
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map), catalog);
        var host = MatchKit.GameSpeedHost(world);
        host.Step(100);
        var bytes = host.Save();
        World.Load(catalog, MatchKit.Registry, SaveGame.Parse(bytes, MatchKit.Registry));
        var failures = ReadAll(bytes, 11, 25, b => World.Load(catalog, MatchKit.Registry, SaveGame.Parse(b, MatchKit.Registry)),
            typeof(InvalidDataException), typeof(SaveFormatException));
        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    sealed class Endpoint : IFileEndpoint
    {
        public readonly Queue<(uint From, byte[] Data)> Inbox = new();
        public readonly List<(uint To, byte[] Data)> Sent = new();
        public void Send(uint to, ReadOnlySpan<byte> data) => Sent.Add((to, data.ToArray()));
        public bool TryTake(out uint from, out byte[] data)
        {
            if (Inbox.TryDequeue(out var m)) { (from, data) = m; return true; }
            (from, data) = (0, Array.Empty<byte>());
            return false;
        }
        public bool Reaches(uint user) => true;
    }

    [Fact]
    public void DamagedAssetshareMessagesAreDroppedOrRefused()
    {
        var parts = Path.Combine(Path.GetTempPath(), $"sadk-untrusted-{Guid.NewGuid():N}");
        try
        {
            // an honest transfer, its messages recorded: the host's answers and the player's request
            var asset = new byte[60_000];
            new Random(3).NextBytes(asset);
            var request = new AssetRequest(SharedAsset.Map, "aa", "", "");
            var (hostSide, playerSide) = (new Endpoint(), new Endpoint());
            var server = new AssetServer(hostSide, _ => new AssetReply(asset, "valley")) { ChunkBytes = 16 * 1024 };
            var fetcher = new AssetFetcher(playerSide);
            fetcher.Fetch(request, Path.Combine(parts, "honest.part"));
            var answers = new List<byte[]>();
            byte[]? asked = null;
            for (int round = 0; round < 50 && !fetcher.Finished; round++)
            {
                fetcher.Pump();
                foreach (var (_, data) in playerSide.Sent) { asked ??= data; hostSide.Inbox.Enqueue((2, data)); }
                playerSide.Sent.Clear();
                server.Pump();
                foreach (var (_, data) in hostSide.Sent) { answers.Add(data); playerSide.Inbox.Enqueue((NetIds.Host, data)); }
                hostSide.Sent.Clear();
            }
            Assert.Equal(asset, Assert.Single(fetcher.Results).Bytes);

            // the player's side: each answer damaged, alone and in a transfer, never throws out of the pump; a transfer a dropped
            // message left under way keeps its part file open until its owner gives it up (RoomAssets: the room's end, the
            // connection's), and then nothing holds the file: an exclusive open succeeds (a handle left open fails it on Linux
            // as on Windows, where it also kept the folder from being deleted)
            var failures = new List<string>();
            int n = 0;
            foreach (var answer in answers)
                failures.AddRange(ReadAll(answer, 100 + n, 12, b =>
                {
                    var side = new Endpoint();
                    var f = new AssetFetcher(side);
                    var part = Path.Combine(parts, $"damaged-{n++}.part");
                    f.Fetch(request, part);
                    f.Pump();
                    side.Inbox.Enqueue((NetIds.Host, answers[0]));
                    side.Inbox.Enqueue((NetIds.Host, b));
                    f.Pump();
                    f.Fail("given up");
                    if (File.Exists(part))
                        using (new FileStream(part, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
                }));
            // the host's side: a damaged request never throws out of the server
            failures.AddRange(ReadAll(asked!, 200, 30, b => new AssetServer(new Endpoint(), _ => new AssetReply(asset, "valley")).Handle(2, b)));
            // a length a peer writes is capped before it is allocated
            Assert.Throws<InvalidDataException>(() => AssetWire.Unpack(new byte[16], 1L << 40));
            Assert.Throws<InvalidDataException>(() => AssetWire.Unpack(new byte[16], 16 * AssetWire.MaxRatio + 1));
            Assert.True(failures.Count == 0, string.Join("\n", failures));

            // an answer from another peer than the host is dropped
            var other = new Endpoint();
            var g = new AssetFetcher(other);
            g.Fetch(request, Path.Combine(parts, "other.part"));
            g.Pump();
            foreach (var answer in answers) other.Inbox.Enqueue((7, answer));
            g.Pump();
            Assert.Empty(g.Results);
            Assert.False(g.Finished);
        }
        finally
        {
            if (Directory.Exists(parts)) Directory.Delete(parts, recursive: true);
        }
    }
}
