using System.Text;
using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Sadk.Tests.Mods;

/// <summary>
/// The player's own set without the mods that cannot be used (docs/remake/mods.md §5): one that does not fit leaves the others
/// on, what requires it goes with it, the player is told in words, and a map's or a room's set stays all or nothing.
/// </summary>
[Collection("harmony")]
public sealed class LeftOutModsTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static string Deps(params string[] xml) => $"<Dependencies>{string.Concat(xml)}</Dependencies>";

    // the base game as a built-in mod of the engine's present version
    ModCatalog Catalog() => kit.Catalog(ModSource.BuiltIn(kit.Mod("core.game", EngineInfo.Version.ToString(), folder: "../base-core.game")));

    // a mod for the game's versions before this one
    void Old(string id) => kit.File(kit.Mod(id, extra: Deps("<Requires id=\"core.game\" version=\"&lt;0.4\"/>")), "data/data.lua", "");

    [Fact]
    public void AModForAnotherVersionGoesWithTheModsThatRequireItAndTheOthersLoad()
    {
        Old("old");
        kit.Mod("needsold", extra: Deps("<Requires id=\"old\"/>"));
        kit.Mod("needsneedsold", extra: Deps("<Requires id=\"needsold\"/>"));
        kit.Mod("worksbeside", extra: Deps("<Optional id=\"old\" version=\"^7\"/>", "<Incompatible id=\"needsold\"/>"));
        kit.Mod("engine9", extra: "<Engine min=\"9.0\"/>");
        kit.Mod("lonely", extra: Deps("<Requires id=\"nowhere\" version=\"^2.1\"/>"));
        kit.Mod("off");
        kit.Mod("needsoff", extra: Deps("<Requires id=\"off\"/>"));
        kit.Mod("good", extra: Deps($"<Requires id=\"core.game\" version=\"^{EngineInfo.Version.Major}.{EngineInfo.Version.Minor}\"/>"));
        kit.Mod("alsogood");
        var enabled = new[] { "old", "needsold", "needsneedsold", "worksbeside", "engine9", "lonely", "needsoff", "gone", "good", "alsogood" };

        var (order, leftOut, errors) = LoadOrder.ResolveUsable(Catalog(), enabled);
        Assert.Empty(errors);
        // what the left-out mods alone stood in the way of loads too
        Assert.Equal(new[] { "core.game", "alsogood", "good", "worksbeside" }, order.Select(m => m.Id));
        Assert.Equal(new[]
        {
            ("gone", LeftOutReason.NotInstalled), ("engine9", LeftOutReason.GameVersion), ("lonely", LeftOutReason.RequiredNotInstalled),
            ("needsoff", LeftOutReason.RequiredOff), ("old", LeftOutReason.GameVersion),
            // the consequences after their causes
            ("needsold", LeftOutReason.RequiredLeftOut), ("needsneedsold", LeftOutReason.RequiredLeftOut),
        }, leftOut.Select(m => (m.Id, m.Reason)));
        Assert.Contains("requires core.game <0.4, but core.game", leftOut.Single(m => m.Id == "old").ToString());

        // the same set as a map or a headless run asks for it: refused whole
        var strict = LoadOrder.Resolve(Catalog(), enabled);
        Assert.Empty(strict.Order);
        Assert.True(strict.Errors.HasErrors);
    }

    [Fact]
    public void OfTwoThatExcludeEachOtherOneStaysAndACycleTakesOnlyItsOwn()
    {
        kit.Mod("a", extra: Deps("<Incompatible id=\"b\"/>"));
        kit.Mod("b", extra: Deps("<Incompatible id=\"a\"/>"));
        kit.Mod("one", extra: Deps("<Requires id=\"two\"/>"));
        kit.Mod("two", extra: Deps("<Requires id=\"one\"/>"));
        kit.Mod("after", extra: Deps("<Optional id=\"one\"/>"));
        kit.Mod("needsone", extra: Deps("<Requires id=\"one\"/>"));
        var (order, leftOut, errors) = LoadOrder.ResolveUsable(Catalog(), new[] { "a", "b", "one", "two", "after", "needsone" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "core.game", "after", "b" }, order.Select(m => m.Id));
        Assert.Equal(new[] { ("a", LeftOutReason.Incompatible), ("one", LeftOutReason.Order), ("two", LeftOutReason.Order), ("needsone", LeftOutReason.RequiredLeftOut) },
            leftOut.Select(m => (m.Id, m.Reason)));
    }

    // a mod whose code does not load is left out by a second load; what is loaded, and so what a match records, is without it
    [Fact]
    public void AModWhoseLoadFailsIsLeftOutAndIsNotInTheMatchSet()
    {
        Old("old");
        kit.CodeMod("godotsim", "GodotSimMod");
        kit.Mod("needsgodotsim", extra: Deps("<Requires id=\"godotsim\"/>"));
        kit.CodeMod("vikings", "VikingsMod");
        var (result, matchSet) = Load("old", "godotsim", "needsgodotsim", "vikings");
        Assert.Empty(result.Errors);
        Assert.Equal(new[] { "vikings" }, result.Loaded);
        Assert.Equal(new[] { "vikings" }, matchSet);
        Assert.Equal(new[] { ("godotsim", LeftOutReason.Failed), ("needsgodotsim", LeftOutReason.RequiredLeftOut), ("old", LeftOutReason.RequiredNotInstalled) },
            result.LeftOut.Select(m => (m.Id, m.Reason)));
        Assert.Contains("must not reference Godot", result.LeftOut[0].Problem);
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    (PlayerSetResult Result, List<string> MatchSet) Load(params string[] enabled)
    {
        ModSet? set = null;
        using var vfs = new VirtualFileSystem();
        var result = PlayerSetLoad.Load(kit.Catalog(), enabled, order =>
        {
            try { set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order); }
            catch (ModLoadException e) { return e.Errors.ToList(); }
            return Array.Empty<Diagnostic>();
        });
        var matchSet = set!.MatchSet.Select(m => m.Id).ToList();
        set.Unload();
        return (result, matchSet);
    }

    [Fact]
    public void AProblemOfNoModIsAnError()
    {
        kit.Mod("good");
        var result = PlayerSetLoad.Load(Catalog(), new[] { "good" }, _ => new[] { new Diagnostic("core.game", DiagnosticSeverity.Error, null, "broken") });
        Assert.Empty(result.Loaded);
        Assert.Equal("broken", Assert.Single(result.Errors).Message);
    }

    // a set made for a map or a room is not made smaller: a mod it needs that does not fit refuses it, and the player's
    // left-out mod, which is no part of what they play with, does not stand in its way
    [Fact]
    public void AMapsAndARoomsSetStayAllOrNothing()
    {
        Old("old");
        kit.File(kit.Mod("good"), "data/data.lua", "");
        var catalog = Catalog();
        var player = LoadOrder.ResolveUsable(catalog, new[] { "old", "good" });
        var loaded = player.Order.Select(m => m.Id).ToList();

        var own = MapModSet.For(MapBrings.None, catalog, loaded, withCode: true);
        Assert.Equal("", own.Key);
        Assert.False(LoadOrder.Resolve(own.Catalog, own.Enabled).Errors.HasErrors);

        var old = catalog.Find("old")!;
        var room = MapModSet.For(MapBrings.None, catalog, loaded, withCode: true, new RoomMods(new[] { ("old", "1.0.0", old.ContentHash) }));
        Assert.Contains(room.Enabled, id => id == "old");
        Assert.Contains(LoadOrder.Resolve(room.Catalog, room.Enabled).Errors.Texts(), e => e.Contains("[old] requires core.game <0.4"));
    }

    // the message in every shipped language: the mod, what it asks for and what is there, where to switch it off, the file for
    // authors, and no line of the log's English
    [Fact]
    public void TheMessageSaysWhatIsWrongAndWhatToDo()
    {
        kit.Mod("mine", "0.2.0", Deps("<Requires id=\"core.game\" version=\"^0.3\"/>"));
        var (_, leftOut, _) = LoadOrder.ResolveUsable(Catalog(), new[] { "mine" });
        var before = Locale.Current;
        try
        {
            foreach (var (language, words) in new[] { ("en", "Mods & Tools"), ("de", "Mods & Werkzeuge") })
            {
                Locale.Current = Texts(language);
                var text = LeftOutMod.Message(leftOut, "sdk/api/migrating-0.4.md");
                foreach (var part in new[] { "mine 0.2.0", "0.3", "0.4", EngineInfo.Version.ToString(), words, "sdk/api/migrating-0.4.md" }) Assert.Contains(part, text);
                Assert.DoesNotContain("requires", text);
                Assert.DoesNotContain("!engine", text);
                Assert.DoesNotContain("{", text);
            }
        }
        finally { Locale.Current = before; }
    }

    // the engine's texts the message uses, alone: other tests that run beside this one look their keys up in Locale too
    static TextService Texts(string language)
    {
        var dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Sadk.sln"))) dir = Path.GetDirectoryName(dir);
        var lines = File.ReadAllLines(Path.Combine(dir!, "src", "Sadk.Presentation", "assets", "game", "language", language, "engine.txt"))
            .Where(l => l.StartsWith("!engine.mods.LeftOutReason.") || l.StartsWith("!engine.modsleftout\t") || l.StartsWith("!engine.versions."));
        var bytes = new MemoryStream();
        using (var zip = new System.IO.Compression.ZipArchive(bytes, System.IO.Compression.ZipArchiveMode.Create, leaveOpen: true))
        using (var s = zip.CreateEntry($"game/language/{language}/engine.txt").Open())
            s.Write(Encoding.UTF8.GetBytes(string.Join("\n", lines) + "\n"));
        var vfs = new VirtualFileSystem();
        vfs.Mount(new ZipLayer("engine", bytes.ToArray()));
        return new TextService(vfs, language);
    }
}
