using System.IO.Compression;
using System.Text;
using Core.Game;
using Sadk.Engine.Assets;
using Sadk.Engine.Lua;
using Sadk.Engine.Text;
using Sadk.Tests.LuaHost;

namespace Sadk.Tests.Text;

/// <summary>
/// The engine's text lookup (docs/remake/assets.md §8): scopes, layers, the per-key fallback, map scope, reloads after
/// layers change, and the <c>txt</c> binding. Tables are in-memory layers with made-up keys and texts.
/// </summary>
public sealed class TextServiceTests
{
    static ZipLayer Layer(string name, params (string Path, string Text)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, text) in files)
            {
                using var s = zip.CreateEntry(path).Open();
                var bytes = Encoding.UTF8.GetBytes(text);
                s.Write(bytes);
            }
        return new ZipLayer(name, ms.ToArray());
    }

    static VirtualFileSystem Vfs(params VfsLayer[] layers)
    {
        var vfs = new VirtualFileSystem();
        foreach (var l in layers) vfs.Mount(l);
        return vfs;
    }

    static readonly VfsLayer Install = Layer("install",
        ("game/language/xx/briefings.txt", "!SAME\tfrom briefings\nB1_1_1\tbriefing line\n"),
        ("game/language/xx/ui.txt", "// a comment\n!SAME\tfrom ui\n!ONLY_BASE\tbase text\n!TWO\tbase two\n!MULTI\tline\\nbreak\n"),
        ("game/language/xx/zz_extra.txt", "!SAME\tfrom an extra file\n"),
        ("game/language/xx/fonts/F.fnt", "font"));

    [Fact]
    public void LooksUpKeysAsWrittenAndShowsAMissingKeyAsItself()
    {
        var t = new TextService(Vfs(Install), "xx");
        Assert.Equal("base text", t.Fetch("!ONLY_BASE"));
        Assert.Equal("briefing line", t.Fetch("B1_1_1"));
        Assert.Equal("line\nbreak", t.Fetch("!MULTI"));
        Assert.Equal("!NOT_THERE", t.Fetch("!NOT_THERE"));
        Assert.Equal("", t.Fetch(""));
        Assert.False(t.TryFetch("!NOT_THERE", out _));
    }

    [Fact]
    public void OriginalFilesKeepTheirOrderAndOtherFilesComeAfter()
    {
        // briefings, ui, ... in the original's order (S 00496b80), then the others by name: the extra file wins
        var t = new TextService(Vfs(Install), "xx");
        Assert.Equal("from an extra file", t.Fetch("!SAME"));
        var noExtra = new TextService(Vfs(Layer("install",
            ("game/language/xx/ui.txt", "!SAME\tfrom ui\n"), ("game/language/xx/briefings.txt", "!SAME\tfrom briefings\n"))), "xx");
        Assert.Equal("from ui", noExtra.Fetch("!SAME"));
    }

    [Fact]
    public void LocalizeLooksUpOnlyTextsStartingWithTheMark()
    {
        var t = new TextService(Vfs(Install), "xx");
        Assert.Equal("base text", t.Localize("!ONLY_BASE"));
        Assert.Equal("ONLY_BASE", t.Localize("ONLY_BASE"));
        Assert.Equal("!NOT_THERE", t.Localize("!NOT_THERE"));
    }

    [Fact]
    public void ChosenLanguageFallsBackPerKeyToTheBaseLanguage()
    {
        var mod = Layer("mod:translation", ("game/language/yy/ui.txt", "!TWO\ttranslated two\n"));
        var t = new TextService(Vfs(Install, mod), "xx", "YY");
        Assert.Equal("yy", t.Language);
        Assert.Equal(new[] { "xx", "yy" }, t.Languages);
        Assert.Equal("translated two", t.Fetch("!TWO"));
        Assert.Equal("base text", t.Fetch("!ONLY_BASE"));
        Assert.Equal("!NOT_THERE", t.Fetch("!NOT_THERE"));
        int changed = 0;
        t.Changed += () => changed++;
        t.SetLanguage("xx");
        Assert.Equal("base two", t.Fetch("!TWO"));
        Assert.Equal(1, changed);
    }

    [Fact]
    public void AModsTableWinsAndGoesWithItsLayer()
    {
        var mod = Layer("mod:x", ("game/language/xx/x.txt", "!TWO\tmod two\n!x.own\tmod's own\n"));
        var vfs = Vfs(Install, mod);
        var t = new TextService(vfs, "xx");
        Assert.Equal("mod two", t.Fetch("!TWO"));
        Assert.Equal("mod's own", t.Fetch("!x.own"));
        vfs.Unmount(mod);
        t.Reload();
        Assert.Equal("base two", t.Fetch("!TWO"));
        Assert.Equal("!x.own", t.Fetch("!x.own"));
    }

    [Fact]
    public void MapScopeComesFirstPerLanguageAndLeavesWithTheMap()
    {
        var t = new TextService(Vfs(Install, Layer("mod:translation", ("game/language/yy/ui.txt", "!TWO\ttranslated two\n"))), "xx", "yy");
        var map = Vfs(Layer("map", ("locale/xx/map.txt", "!TWO\tmap two\nMAP_TITLE\tmap title\n"), ("locale/xx/more.txt", "MAP_TITLE\tnot first\n")),
                      Layer("overlay", ("locale/yy/map.txt", "MAP_ONLY_YY\tmap yy\n")));
        t.EnterMap(map);
        Assert.True(t.HasMap);
        // the chosen language wins over the map scope in the base language
        Assert.Equal("translated two", t.FetchMap("!TWO"));
        Assert.Equal("map yy", t.FetchMap("MAP_ONLY_YY"));
        // map.txt is read before the language folder's other files, so they may add to it or replace its keys
        Assert.Equal("not first", t.FetchMap("MAP_TITLE"));
        // the game's own UI never sees the map's keys
        Assert.Equal("MAP_TITLE", t.Fetch("MAP_TITLE"));
        t.SetLanguage("xx");
        Assert.Equal("map two", t.FetchMap("!TWO"));
        Assert.Equal("base two", t.Fetch("!TWO"));
        t.LeaveMap();
        Assert.False(t.HasMap);
        Assert.Equal("base two", t.FetchMap("!TWO"));
        Assert.Equal("MAP_TITLE", t.FetchMap("MAP_TITLE"));
    }

    [Fact]
    public void IsValidAsksTheBaseLanguageOnly()
    {
        var t = new TextService(Vfs(Install, Layer("mod:translation", ("game/language/yy/ui.txt", "!ONLY_YY\tyy\n"))), "xx", "yy");
        Assert.True(t.IsValid("!ONLY_BASE"));
        Assert.False(t.IsValid("!ONLY_YY"));
        Assert.False(t.IsValid(""));
        t.EnterMap(Vfs(Layer("map", ("locale/xx/map.txt", "B9_1_1\tpage\n"))));
        Assert.True(t.IsValid("B9_1_1"));
    }

    [Fact]
    public void LanguageFilesFallBackToTheBaseLanguage()
    {
        var t = new TextService(Vfs(Install, Layer("mod:translation", ("game/language/yy/ui.txt", "!A\ta\n"))), "xx", "yy");
        Assert.Equal("game/language/xx/fonts/F.fnt", t.LanguageFile("fonts/F.fnt"));
        var own = new TextService(Vfs(Install, Layer("mod:font", ("game/language/yy/fonts/F.fnt", "font"))), "xx", "yy");
        Assert.Equal("game/language/yy/fonts/F.fnt", own.LanguageFile(@"fonts\F.fnt"));
    }

    [Fact]
    public void APictureOutsideTheLanguageFolderHasItsVariantInTheLanguagesFolder()
    {
        var vfs = Vfs(Install, Layer("engine", ("game/language/yy/gfx/T.png", "png")));
        var t = new TextService(vfs, "xx", "yy");
        Assert.Equal("game/language/yy/gfx/T.dds", t.LocalizedPath(@"game\gfx\T.dds"));
        // the variant may be in another format of the kind, as RenderContext.Find resolves it
        Assert.Equal("game/language/yy/gfx/T.png", vfs.Resolve(t.LocalizedPath("game/gfx/T.dds")!, AssetKinds.Texture)?.Path);
        Assert.Null(t.LocalizedPath("game/language/xx/fonts/F.fnt"));
        Assert.Null(t.LocalizedPath("locale/xx/map.txt"));
    }

    [Fact]
    public void AnUnknownBaseLanguageIsTheInstallationsOnlyFolder()
    {
        Assert.Equal("xx", new TextService(Vfs(Install), "").BaseLanguage);
        var two = Layer("install", ("game/language/xx/ui.txt", "!A\ta\n"), ("game/language/yy/ui.txt", "!A\tb\n"));
        var t = new TextService(Vfs(two), null);
        Assert.Equal("", t.BaseLanguage);
        Assert.Equal("!A", t.Fetch("!A"));
    }

    [Fact]
    public void TheLocaleFacadeUsesTheCurrentService()
    {
        var before = Locale.Current;
        try
        {
            Locale.Current = null;
            Assert.Equal("!ONLY_BASE", Locale.Fetch("!ONLY_BASE"));
            Locale.Current = new TextService(Vfs(Install), "xx");
            Assert.Equal("base text", Locale.Fetch("!ONLY_BASE"));
            Assert.Equal("plain", Locale.Localize("plain"));
        }
        finally { Locale.Current = before; }
    }

    [Fact]
    public void FormatPutsInValuesWithTheLanguagesNumbersAndSurvivesBadBraces()
    {
        var before = Locale.Current;
        try
        {
            var tables = Layer("engine",
                ("game/language/de/engine.txt", "!t.size\t{0:F1} GB frei in {1}\n!t.bad\t{0 GB\n"),
                ("game/language/en/engine.txt", "!t.size\t{0:F1} GB free in {1}\n"));
            Locale.Current = new TextService(Vfs(tables), "de");
            Assert.Equal("1,3 GB frei in C:", Locale.Format("!t.size", 1.34, "C:"));
            Assert.Equal("{0 GB", Locale.Format("!t.bad", 1));
            Locale.Current = new TextService(Vfs(tables), "en");
            Assert.Equal("1.3 GB free in C:", Locale.Format("!t.size", 1.34, "C:"));
            Assert.Equal("!t.none", Locale.Format("!t.none", 1));
        }
        finally { Locale.Current = before; }
    }

    [Fact]
    public void TxtIsValidAnswersFromTheBaseLanguage()
    {
        var text = new TextService(Vfs(Install, Layer("mod:translation", ("game/language/yy/ui.txt", "!ONLY_YY\tyy\n"))), "xx", "yy");
        var libraries = new LuaLibraries();
        var lib = new TxtLibrary(text);
        libraries.Add(LuaContext.Match, new LuaLibraryEntry("txt", "core.game", st => st.Install(lib)));
        using var s = new LuaTestState(libraries: libraries);
        Assert.Equal("true false false", s.Eval("return tostring(txt.isValid('!ONLY_BASE')) .. ' ' .. tostring(txt.isValid('!ONLY_YY')) .. ' ' .. tostring(txt.isValid('nope'))"));
    }

    [Theory]
    [InlineData("game/language/de/ui.txt", "de")]
    [InlineData("Game/Language/EN/mods.txt", "en")]
    [InlineData("locale/fr/map.txt", "fr")]
    [InlineData("game/language/ui.txt", null)]
    [InlineData("mods/x/strings.txt", null)]
    public void LanguageOfATableFile(string path, string? language) => Assert.Equal(language, TextService.LanguageOf(path));
}
