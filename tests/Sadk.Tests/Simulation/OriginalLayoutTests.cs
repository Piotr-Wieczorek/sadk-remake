using Core.Game.Navy;
using Core.Game.Settlers;
using Sadk.Engine.Simulation;
using Xunit;
using Xunit.Abstractions;

namespace Sadk.Tests.Simulation;

/// <summary>
/// A <c>.aav</c> the remake writes is the original's save up to the end of its logic part (save-format.md §2.5), but for the
/// exploration, which it writes in its own form (<c>Map Exploration</c> v2: the planes held, a byte a cell; <see cref="RemakeTags"/>);
/// the original's reader would stop after the chests, where the remake part begins. Three proofs, since the original cannot run here:
/// <list type="number">
/// <item>Structural: the save's original part, read by the remake's reader in the original's mode (no remake part, no
/// record tails), reads every record to its last byte (<see cref="SaveGame.LogicUnread"/> 0), and every section tag in it has
/// a name and version that the original's own saves carry.</item>
/// <item>Byte comparison: each save of the original (<see cref="OriginalSaveTests"/>' folder) loaded and saved at once is the
/// source section by section, except where the state itself differs after a load (<see cref="Explained"/>).</item>
/// <item>Round trip: a match run 3000 ticks, saved and loaded has the same state hashes and saves to the same bytes; so does
/// its save in the layout before the record tails (<see cref="World.SaveInlineForm"/>).</item>
/// </list>
/// </summary>
public class OriginalLayoutTests(ITestOutputHelper output)
{
    /// <summary>
    /// Loads the original's part of a save (<see cref="SaveLayout.OriginalPart"/>) as one of the original's saves: the map part,
    /// then the logic part read to its last byte without the remake part's tails and extensions.
    /// </summary>
    static (World World, List<SaveLayout.Tag> Tags) LoadAsOriginal(byte[] bytes)
    {
        var part = SaveLayout.OriginalPart(bytes);
        Assert.True(part.Length < bytes.Length, "the save has no remake part");
        var (save, world, tags) = SaveLayout.LoadTraced(part, MatchKit.Catalog());
        Assert.True(save.RemakeOffset < 0);
        Assert.Equal(0, save.LogicUnread);
        return (world, tags);
    }

    // the remake's own forms of sections of the original's part: the exploration's planes held (MapSystem, S2mWriter; the
    // remake's saves are not for the original's game, docs/known-bugs.md, 2026-12-10)
    static readonly HashSet<(string, int)> RemakeTags = [("Map Exploration", 2)];

    // the tags (name, version) the original's saves carry: every one a remake save writes must be among them or the remake's own
    static readonly Lazy<HashSet<(string, int)>> OriginalTags = new(() =>
    {
        var set = new HashSet<(string, int)>();
        foreach (var file in OriginalSaveTests.Saves().Select(o => (string)o[0]))
        {
            var plain = SaveGame.ReadFile(Path.Combine(OriginalSaveTests.Folder!, file), MatchKit.Registry).Data;
            set.UnionWith(SaveLayout.LoadTraced(plain, MatchKit.Catalog()).Tags.Select(t => (t.Name, t.Version)));
        }
        return set;
    });

    /// <summary>
    /// The differences an original save keeps after the remake's load and save, each a state the load changes or a value the
    /// remake does not keep, by the last tag before the bytes that differ (or before the tags that differ), with the test
    /// that the difference is that one.
    /// </summary>
    static readonly (string Tag, string Why, Func<SaveLayout.Difference, bool> Is)[] Explained =
    {
        // map part: LogicSystem's three timing floats are the tick driver's, a new driver's after a load (save-format.md §3.2)
        ("LogicSystem", "the tick driver's timing floats", d => d.Kind == "values"),
        // the letters (message type 8) are dropped by the load, as Messages::Load S 005c2520 drops them: the count, and the
        // messages after the first letter pair up shifted
        ("Messages", "letters dropped by the load", _ => true),
        ("Message", "letters dropped by the load", _ => true),
        ("PatternCursor", "letters dropped by the load", d => d.Path.Contains("Message")),
        ("uniqueId", "letters dropped by the load", _ => true),
        // a settler standing still: SettlerMovement::PostLoad S 00657960 clears its route-end request
        ("PatternCursor", "the route-end request cleared by the post-load", d => d.Kind == "values" && d.A.Length == 24 && OnlyInt(d, 20, 1, 0)),
        // the container's padding after the logic part's last value (the chests' enabled bool, or the last chest's progress
        // before it): FileStreamCrypt::Close takes the plaintext size from the memory stream's capacity (S 00412270; initial
        // 0x400, grown by 0x80), so the original's data runs on to a multiple of 0x80 with the buffer's unused bytes (zero, or
        // 0xBAADF00D); the reader never reads them (save-format.md §2.5)
        ("Logic ChestSystem", "the container's padding after the last section", ContainerPadding),
        ("PatternCursor", "the container's padding after the last section", ContainerPadding),
        // the exploration in the remake's form (the planes held, a byte a cell): its cells are the source's (PlayerPlaneTests)
        ("Map Territory", "the exploration in the remake's form", d => d.Kind == "tags [Map Exploration v1] | [Map Exploration v2]"),
        // a walking animal's time stamp: Animal::PostLoad S 00541bf0 clamps it to the tick / 10, as the remake's post-load does
        ("logic UniqueId", "an animal's time stamp clamped by the post-load", d => d.Path.EndsWith("Resources Animal > logic UniqueId")
            && d.Kind == "values" && d.A.Length == 24 && d.A.AsSpan(0, 20).SequenceEqual(d.B.AsSpan(0, 20))
            && BitConverter.ToSingle(d.B, 20) < BitConverter.ToSingle(d.A, 20)),
    };

    // whether the source's last section is the remake's followed by less than 0x80 bytes of the container's padding
    static bool ContainerPadding(SaveLayout.Difference d) =>
        d.Kind == "length" && d.A.Length > d.B.Length && d.A.Length - d.B.Length < 0x80 && d.A.AsSpan(0, d.B.Length).SequenceEqual(d.B);

    // whether two sections differ only in the i32 at an offset, which is a in the source and b in the remake's
    static bool OnlyInt(SaveLayout.Difference d, int at, int a, int b) =>
        d.A.Length == d.B.Length && d.A.Length >= at + 4
        && BitConverter.ToInt32(d.A, at) == a && BitConverter.ToInt32(d.B, at) == b
        && d.A.AsSpan(0, at).SequenceEqual(d.B.AsSpan(0, at)) && d.A.AsSpan(at + 4).SequenceEqual(d.B.AsSpan(at + 4));

    [Heavy]
    [Theory]
    [MemberData(nameof(OriginalSaveTests.Saves), MemberType = typeof(OriginalSaveTests))]
    public void AnOriginalSaveSavedAtOnceIsItsSourceSectionBySection(string file)
    {
        if (!MatchKit.Available || OriginalSaveTests.Folder is not { } folder) return;
        var plain = SaveGame.ReadFile(Path.Combine(folder, file), MatchKit.Registry).Data;
        var (save, world, sourceTags) = SaveLayout.LoadTraced(plain, MatchKit.Catalog());
        // the original found the map's script at the load when the source names one (GameScript_LoadMapScript S 005b1fe0):
        // loaded again with the script, so the remake writes its path too; a map this installation lacks (a player's own
        // map) has no script to find, and the remake writes the path empty
        bool scriptMissing = false;
        if (NamesMapScript(plain, sourceTags))
        {
            if (MapScriptOf(save.Map.Info.Name) is { } script) (_, world, _) = SaveLayout.LoadTraced(plain, MatchKit.Catalog(), script);
            else scriptMissing = true;
        }
        var bytes = MatchKit.Host(world).Save();
        var (again, tags) = LoadAsOriginal(bytes);
        Assert.Equal(world.System<NavySystem>().Ships.Count, again.System<NavySystem>().Ships.Count);
        Assert.Equal(world.System<SettlerSystem>().All.Count(), again.System<SettlerSystem>().All.Count());
        var part = SaveLayout.OriginalPart(bytes);
        var differences = SaveLayout.Compare(plain, sourceTags, plain.Length, part, tags, part.Length);
        var unexplained = new List<SaveLayout.Difference>();
        foreach (var group in differences.GroupBy(d => (d.Path, d.Kind.StartsWith("tags") ? d.Kind : d.Kind)))
        {
            var d = group.First();
            var why = Explained.FirstOrDefault(e => LastTag(d) == e.Tag && group.All(e.Is)).Why
                ?? (scriptMissing && d.Tag == "GameScript" && d.Kind == "length" ? "the map's script is not installed" : null);
            output.WriteLine($"{group.Count()}x {d}  [{why ?? "UNEXPLAINED"}]");
            if (why is null) unexplained.AddRange(group.Where(x => !Explained.Any(e => LastTag(x) == e.Tag && e.Is(x))));
        }
        Assert.True(unexplained.Count == 0, string.Join("\n", unexplained.Take(20).Select(d => d.ToString())));
    }

    // whether the source's GameScript section holds a script path (a non-empty string ending in .lua)
    static bool NamesMapScript(byte[] plain, List<SaveLayout.Tag> tags)
    {
        int i = tags.FindIndex(t => t.Name == "GameScript");
        if (i < 0) return false;
        int end = i + 1 < tags.Count ? tags[i + 1].Offset : plain.Length;
        return System.Text.Encoding.ASCII.GetString(plain, tags[i].Offset, end - tags[i].Offset).Contains(".lua", StringComparison.Ordinal);
    }

    // the installed map's script, null when the installation has no such map or the map no script
    static MapScriptSource? MapScriptOf(string map)
    {
        try { return MatchKit.Map(map).ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport); }
        catch (FileNotFoundException) { return null; }
    }

    // the tag a difference follows; the tags left at the end are the chests', the last section of the logic part
    static string LastTag(SaveLayout.Difference d) => d.Path == "(end)" ? "Logic ChestSystem" : d.Tag;

    [Heavy]
    [Fact]
    public void AMatchSavedAfter3000TicksIsTheOriginalsLayoutAndLoadsBackWhole()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        var world = MatchKit.Build(map);
        var host = MatchKit.Host(world);
        host.Step(3000);
        var bytes = host.Save();
        var hashes = world.ComputeStateHashes();

        // 1. the original's part reads to its last byte in the original's mode, with tags the original writes
        var (asOriginal, tags) = LoadAsOriginal(bytes);
        Assert.Equal(world.Tick, asOriginal.Tick);
        Assert.Equal(world.System<SettlerSystem>().All.Count(), asOriginal.System<SettlerSystem>().All.Count());
        if (OriginalSaveTests.Folder is not null && OriginalTags.Value.Count > 0)
        {
            var foreign = tags.Select(t => (t.Name, t.Version)).Distinct().Where(t => !OriginalTags.Value.Contains(t) && !RemakeTags.Contains(t)).ToList();
            Assert.True(foreign.Count == 0, "tags no save of the original carries: " + string.Join(", ", foreign));
        }

        // 3. the whole save loads back with the same state and saves to the same bytes
        var save = SaveGame.Parse(bytes, MatchKit.Registry);
        Assert.Equal(6, SaveGame.RemakeVersion);
        Assert.NotNull(save.Tails);
        var loaded = World.Load(world.Catalog, MatchKit.Registry, save);
        var differ = loaded.ComputeStateHashes().Zip(hashes).Where(p => p.First.Hash != p.Second.Hash).Select(p => p.First.Id).ToList();
        Assert.True(differ.Count == 0, "state hashes differ: " + string.Join(", ", differ));
        Assert.Equal(bytes, MatchKit.Host(loaded).Save());

        // a save of the layout before the tails (remake part v4: the remake's fields inline behind the records) loads as whole: the
        // same state, and it saves back to its own form. What only a tail carries (the players' building counts, the order index, the
        // sacrifices' pause and lock maps) it has not: its load leaves those as the original's load does
        var inlineBytes = world.SaveInlineForm(host.CurrentLogicClock);
        var inline = SaveGame.Parse(inlineBytes, MatchKit.Registry);
        Assert.Null(inline.Tails);
        var fromInline = World.Load(world.Catalog, MatchKit.Registry, inline);
        differ = fromInline.ComputeStateHashes().Zip(hashes).Where(p => p.First.Hash != p.Second.Hash).Select(p => p.First.Id).ToList();
        Assert.True(differ.Count == 0, "state hashes differ after the inline form's load: " + string.Join(", ", differ));
        Assert.Equal(inlineBytes, fromInline.SaveInlineForm(MatchKit.Host(fromInline).CurrentLogicClock));
    }
}
