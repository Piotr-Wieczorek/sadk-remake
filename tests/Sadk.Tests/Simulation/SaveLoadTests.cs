using Sadk.Engine.Assets;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Formats.Map;
using Sadk.Session;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// Save and load (save-format.md; docs/remake/sim-boundary.md §9): the container and the map part's writer against the shipped
/// files, and the round trip of a running match: a world saved after a tick and loaded again continues with the same checksum
/// and state hash after every tick as the world that kept running, and a save of the loaded world is the same bytes.
/// </summary>
public sealed class SaveLoadTests
{
    static readonly string[] AllMaps = Enumerable.Range(1, 11).Select(i => $"C{i:00}").Concat(MatchKit.FreeGameMaps).ToArray();

    // the scripted sessions of the remake's measurements (sim-boundary.md §6.8, §6.9, §6.12) on MP_2P_steinfjord
    const string Woodcutter = """
        0 core.game.placebuilding {"Type": 1519546275, "X": 46, "Y": 60}
        1 core.game.startstreet {"X": 46, "Y": 59, "Water": false}
        1 core.game.extendstreet {"X": 46, "Y": 55}
        """;

    const string Attack = """
        0 core.game.placebuilding {"Type": 317093379, "X": 52, "Y": 56}
        1 core.game.startstreet {"X": 52, "Y": 55, "Water": false}
        1 core.game.extendstreet {"X": 46, "Y": 55}
        1400 core.game.attack {"Building": 69627, "Fraction": 1.0}
        """;

    const string Upgrade = """
        2 core.game.placebuilding {"Type": 317093379, "X": 51, "Y": 56}
        3 core.game.startstreet {"X": 46, "Y": 55, "Water": false}
        3 core.game.extendstreet {"X": 51, "Y": 55}
        1200 core.game.startupgrade {"Building": 69631}
        2000 core.game.cancelupgrade {"Building": 69631}
        2100 core.game.startupgrade {"Building": 69631}
        2400 core.game.pauseconstruction {"Building": 69631}
        2500 core.game.continueconstruction {"Building": 69631}
        """;

    [Fact]
    public void TheContainerWriterIsReadByTheReader()
    {
        var plain = new byte[5000];
        new Random(7).NextBytes(plain.AsSpan(0, 2000));
        for (int i = 2000; i < plain.Length; i++) plain[i] = (byte)(i % 7 == 0 ? 0 : i / 300);
        foreach (var name in new[] { "Autosave.aav", "settings.cfg", "C02.sav", "x.s2m" })
        {
            var blob = SadkContainer.Encrypt(plain, name);
            Assert.True(SadkContainer.IsEncrypted(blob));
            Assert.Equal(plain, SadkContainer.Decrypt(blob, name));
            Assert.True(blob.Length < plain.Length, $"{name}: {blob.Length} bytes for {plain.Length}");
        }
        // a .aav keeps the base key, so it decrypts under any .aav name; another extension mixes its name into the key
        Assert.Equal(plain, SadkContainer.Decrypt(SadkContainer.Encrypt(plain, "a.aav"), "b.aav"));
        Assert.Throws<InvalidDataException>(() => SadkContainer.Decrypt(SadkContainer.Encrypt(plain, "a.sav"), "b.sav"));
    }

    /// <summary>
    /// The container's packer allocates its output and the container, not a table as large as its input: it kept a chain link
    /// for every input position (four bytes a byte, 704 MB for the 184 MB save of a late 1024 x 1024 match), of which it follows
    /// only those within the window of 1024 bytes.
    /// </summary>
    [Fact]
    public void TheContainerPacksWithoutATableAsLargeAsItsInput()
    {
        // records that repeat with small changes, as a save's do, packed to about a third
        var plain = new byte[4 << 20];
        var random = new Random(11);
        for (int i = 0; i < plain.Length; i += 64)
        {
            for (int k = 0; k < 64 && i + k < plain.Length; k++) plain[i + k] = (byte)(k < 8 ? random.Next(256) : k * 3);
        }
        SadkContainer.Encrypt(plain, "warm.aav");
        long before = GC.GetAllocatedBytesForCurrentThread();
        var blob = SadkContainer.Encrypt(plain, "pack.aav");
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(plain, SadkContainer.Decrypt(blob, "pack.aav"));
        Assert.True(allocated < plain.Length, $"{allocated} bytes allocated to pack {plain.Length} into {blob.Length}");
    }

    /// <summary>
    /// A save writes the map part into its own writer and starts that writer at the size of the world's last save (or the save
    /// it was loaded from), so a second save allocates about its bytes twice (the writer and the array it returns) and the
    /// map's exported grids: a writer that grew from 256 KB by doubling, and a map part written into a writer of its own and
    /// copied, made about seven times a big save's bytes.
    /// </summary>
    [Fact]
    public void ASecondSaveAllocatesItsBytesAboutTwice()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_6P_ship_ahoi"));
        var host = MatchKit.Host(world);
        host.Step(20);
        int length = host.Save().Length;
        host.Step(1);
        long before = GC.GetAllocatedBytesForCurrentThread();
        var bytes = host.Save();
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.True(allocated < 4L * bytes.Length, $"{allocated} bytes allocated for a save of {bytes.Length} (the first {length})");
    }

    [Fact]
    public void TheMapPartWriterReproducesEveryShippedMap()
    {
        if (!MatchKit.Available) return;
        foreach (var name in AllMaps)
        {
            var bytes = WorldPart(name);
            var map = MatchMaps.Parse(bytes, MatchKit.Registry);
            var written = S2mWriter.Write(map);
            Assert.True(written.Length <= bytes.Length, $"{name}: {written.Length} bytes written, the file has {bytes.Length}");
            int diff = written.AsSpan().CommonPrefixLength(bytes);
            Assert.True(diff == written.Length, $"{name}: differs at byte 0x{diff:x}");
            Assert.True(bytes.AsSpan(written.Length).IndexOfAnyExcept((byte)0) < 0, $"{name}: more than padding after the map part");
        }
    }

    static byte[] WorldPart(string name)
    {
        var entry = MatchKit.Vfs.Resolve("maps/" + name, AssetKinds.Map) ?? throw new FileNotFoundException(name);
        using var package = MapPackage.Open(MatchKit.Vfs, entry);
        var file = package.Files.Find($"world/{package.Name}.s2m") ?? throw new FileNotFoundException($"{name}: no world part");
        return package.Files.ReadAllBytes(file);
    }

    // Each round trip is a class of its own, so they run in parallel (xunit runs one class's tests one after another).

    /// <summary>
    /// Every shipped map saved and loaded at its start.
    /// </summary>
    public sealed class StartRoundTrip(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void EveryShippedMapRoundTripsAtTheStart()
        {
            if (!MatchKit.Available) return;
            var failures = new List<string>();
            foreach (var name in AllMaps)
                failures.AddRange(RoundTrip(output, name, "", new[] { -1, 0 }, 50));
            Assert.Empty(failures);
        }
    }

    /// <summary>
    /// A woodcutter's construction saved and loaded.
    /// </summary>
    public sealed class ConstructionRoundTrip(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void AConstructionRoundTrips()
        {
            if (!MatchKit.Available) return;
            Assert.Empty(RoundTrip(output, "MP_2P_steinfjord", Woodcutter, new[] { 200, 900 }, 2000));
        }
    }

    /// <summary>
    /// An attack saved and loaded during its fight.
    /// </summary>
    public sealed class FightRoundTrip(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void AFightRoundTrips()
        {
            if (!MatchKit.Available) return;
            Assert.Empty(RoundTrip(output, "MP_2P_steinfjord", Attack, new[] { 1450, 1700 }, 2500, computers: false));
        }
    }

    /// <summary>
    /// A guard house's upgrade saved and loaded while it runs.
    /// </summary>
    public sealed class UpgradeRoundTrip(ITestOutputHelper output)
    {
        [Heavy]
        [Fact]
        public void AnUpgradeRoundTrips()
        {
            if (!MatchKit.Available) return;
            Assert.Empty(RoundTrip(output, "MP_2P_steinfjord", Upgrade, new[] { 2050, 3570 }, 4200));
        }
    }

    /// <summary>
    /// One run of the session to <paramref name="end"/>, recording the checksum and state hash after every tick and saving at
    /// each of <paramref name="saveTicks"/> (before that tick's commands); then each save is loaded, saved again (the bytes must
    /// be equal) and run to the end with the commands from its tick on. Returns what differed.
    /// </summary>
    static List<string> RoundTrip(ITestOutputHelper output, string mapName, string script, int[] saveTicks, int end, bool computers = true)
    {
        var map = MatchKit.Map(mapName);
        var catalog = MatchKit.Catalog();
        var commands = Parse(script, catalog);
        // computers: false plays the computer slots by remote humans. The fight's round trip needs it: with the computer player
        // building, a load rebuilds the village's order index from the order vector as the original does (S 005625c0), so the
        // settler orders are served in another order than in the uninterrupted game and the two part (AiSaveTests)
        var world = MatchKit.Build(map, computers ? null : MatchKit.WithoutComputers(map), catalog);
        var host = MatchKit.GameSpeedHost(world);
        var reference = new Dictionary<int, (uint Checksum, uint State, IReadOnlyList<(string Id, uint Hash)> Systems)>();
        var saves = new List<(int Tick, byte[] Bytes)>();
        Drive(host, world, commands, end, t =>
        {
            reference[t] = (world.ComputeStateHash(), world.ComputeStateHash(), world.ComputeStateHashes());
            if (Array.IndexOf(saveTicks, t) >= 0) saves.Add((t, host.Save()));
        });
        var failures = new List<string>();
        foreach (var (tick, bytes) in saves)
        {
            var file = SadkContainer.Decrypt(SadkContainer.Encrypt(bytes, "test.aav"), "test.aav");
            var loaded = World.Load(catalog, MatchKit.Registry, SaveGame.Parse(file, MatchKit.Registry));
            foreach (var w in loaded.BuildWarnings) output.WriteLine($"{mapName} @{tick}: warning: {w}");
            Assert.Equal(tick, loaded.Tick);
            var loadedHost = MatchKit.GameSpeedHost(loaded);
            loadedHost.Flush();
            var again = loadedHost.Save();
            if (!again.AsSpan().SequenceEqual(bytes))
                failures.Add($"{mapName} @{tick}: saved again, the bytes differ at 0x{again.AsSpan().CommonPrefixLength(bytes):x}");
            string? diverged = null;
            Drive(loadedHost, loaded, commands.Where(c => c.Tick >= tick).ToList(), end, t =>
            {
                if (diverged is not null) return;
                // every system's state hash, the computer players' included
                var r = reference[t];
                var differ = loaded.ComputeStateHashes().Zip(r.Systems).Where(p => p.First.Hash != p.Second.Hash)
                    .Select(p => p.First.Id).ToList();
                if (differ.Count == 0) return;
                diverged = $"{mapName} @{tick}: diverged at tick {t}: {string.Join(", ", differ)}";
            }, () => diverged is not null);
            if (diverged is not null) failures.Add(diverged);
            output.WriteLine($"{mapName} @{tick}: {bytes.Length} bytes, {diverged ?? $"equal to tick {end}"}");
        }
        return failures;
    }

    static List<(int Tick, IGameCommand Command)> Parse(string script, SimulationCatalog catalog)
    {
        var json = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
        var result = new List<(int, IGameCommand)>();
        foreach (var raw in script.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            var parts = line.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            Assert.True(catalog.Commands.TryGet(parts[1], out var type), parts[1]);
            result.Add((int.Parse(parts[0]), (IGameCommand)System.Text.Json.JsonSerializer.Deserialize(parts.Length > 2 ? parts[2] : "{}", type.Type, json)!));
        }
        return result;
    }

    static void Drive(SimHost host, World world, List<(int Tick, IGameCommand Command)> commands, int end, Action<int> atTick, Func<bool>? stop = null)
    {
        int next = 0;
        while (true)
        {
            atTick(world.Tick);
            if (stop?.Invoke() == true) return;
            while (next < commands.Count && commands[next].Tick <= world.Tick) host.Submit(commands[next++].Command, force: true);
            if (world.Tick >= end) return;
            host.Step(1);
        }
    }
}
