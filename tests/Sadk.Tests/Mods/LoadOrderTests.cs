using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

public sealed class LoadOrderTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static string Deps(params string[] xml) => $"<Dependencies>{string.Concat(xml)}</Dependencies>";

    [Theory]
    [InlineData("^1.2", "1.2.0", true)] [InlineData("^1.2", "1.9.9", true)] [InlineData("^1.2", "2.0.0", false)] [InlineData("^1.2", "1.1.9", false)]
    [InlineData("^0.3", "0.3.5", true)] [InlineData("^0.3", "0.4.0", false)] [InlineData("~1.2.3", "1.2.9", true)] [InlineData("~1.2.3", "1.3.0", false)]
    [InlineData(">=1.2 <2", "1.5.0", true)] [InlineData(">=1.2 <2", "2.0.0", false)] [InlineData("1.x", "1.7.0", true)] [InlineData("1.x", "2.0.0", false)]
    [InlineData("*", "9.9.9", true)] [InlineData("=1.2.3", "1.2.3", true)] [InlineData("=1.2.3", "1.2.4", false)] [InlineData("1.0 || ^3", "3.1.0", true)]
    [InlineData("^1.0", "1.0.0-beta", false)]
    public void VersionRanges(string range, string version, bool contains) =>
        Assert.Equal(contains, VersionRange.Parse(range).Contains(SemVer.Parse(version)));

    [Fact]
    public void ChangesTheSimulationIsReadFromTheContents()
    {
        kit.File(kit.Mod("looks"), "assets/textures/a.dds", "x");
        kit.File(kit.Mod("options"), "data/settings.lua", "-- settings only");
        kit.File(kit.Mod("rules"), "data/data-updates.lua", "-- a registry change");
        kit.File(kit.Mod("library"), "scripts/helpers.lua", "return {}");
        kit.Mod("code", extra: "<Assemblies><Simulation>bin/Code.dll</Simulation></Assemblies>");
        var zipped = kit.Mod("zipped");
        kit.File(zipped, "data/data.lua", "-- a registry change");
        System.IO.Compression.ZipFile.CreateFromDirectory(zipped, zipped + ".zip");
        Directory.Delete(zipped, true);
        var catalog = kit.Catalog();
        Assert.Empty(catalog.Problems);
        Assert.Equal(new[] { "code", "library", "rules", "zipped" },
            catalog.Mods.Where(m => m.ChangesSimulation).Select(m => m.Id).Order(StringComparer.Ordinal));
    }

    /// <summary>
    /// <c>&lt;LoadBefore&gt;</c> (mods.md §5): an edge of the load order without a dependency. The named mod comes after the
    /// naming one when both are in the set; absent, it is no error; it closes a cycle with dependencies as any edge does; a mod
    /// cannot name a built-in mod there.
    /// </summary>
    [Fact]
    public void LoadBeforeOrdersWithoutADependency()
    {
        var game = kit.Mod("core.game", folder: "../base-core.game");
        kit.Mod("alpha");
        kit.Mod("zeta", extra: Deps("<LoadBefore id=\"alpha\"/>", "<LoadBefore id=\"absent\"/>"));
        var catalog = kit.Catalog(ModSource.BuiltIn(game));
        Assert.Empty(catalog.Problems);
        Assert.Equal(new[] { "alpha", "absent" }, catalog.Find("zeta")!.Manifest.LoadBefore);
        Assert.Empty(catalog.Find("zeta")!.Manifest.Dependencies);
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "alpha", "zeta" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "core.game", "zeta", "alpha" }, order.Select(m => m.Id));
        // without the named mod the naming one loads alone
        Assert.Equal(new[] { "core.game", "zeta" }, LoadOrder.Resolve(catalog, new[] { "zeta" }).Order.Select(m => m.Id));

        kit.Mod("loop", extra: Deps("<Requires id=\"beta\"/>", "<LoadBefore id=\"beta\"/>"));
        kit.Mod("beta");
        kit.Mod("early", extra: Deps("<LoadBefore id=\"core.game\"/>"));
        catalog = kit.Catalog(ModSource.BuiltIn(game));
        Assert.Contains("cycle", Assert.Single(LoadOrder.Resolve(catalog, new[] { "loop", "beta" }).Errors.Errors).Message);
        var early = Assert.Single(LoadOrder.Resolve(catalog, new[] { "early" }).Errors.Errors);
        Assert.Equal(("early", "cannot load before core.game: the built-in mods load before every other mod"), (early.Owner, early.Message));
    }

    [Fact]
    public void DependenciesFirstThenIdsOrdinal()
    {
        kit.Mod("zeta");
        kit.Mod("alpha", extra: Deps("<Requires id=\"zeta\" version=\"^1\"/>"));
        kit.Mod("middle", extra: Deps("<Optional id=\"alpha\"/>"));
        kit.Mod("beta");
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "middle", "alpha", "zeta", "beta" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "beta", "zeta", "alpha", "middle" }, order.Select(m => m.Id));
    }

    [Fact]
    public void NoModIsForcedInAndNoIdIsOrderedSpecially()
    {
        Assert.Empty(LoadOrder.Resolve(kit.Catalog(), Array.Empty<string>()).Order);
        kit.Mod("core.game");
        kit.Mod("layers", extra: Deps("<Requires id=\"core.game\"/>"));
        kit.Mod("aaa");
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "aaa", "layers", "core.game" });
        Assert.Empty(errors);
        // a mod that wraps core.game's rules is ordered as any other: after what it requires, else by its id
        Assert.Equal(new[] { "aaa", "core.game", "layers" }, order.Select(m => m.Id));
    }

    /// <summary>
    /// A profile that names a mod no longer installed (removed, or retired as <c>refined</c> was) still loads the others: the
    /// missing mod is a warning and is left out. A mod that requires it stays an error.
    /// </summary>
    [Fact]
    public void AnEnabledModThatIsNotInstalledIsAWarning()
    {
        kit.Mod("kept");
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "kept", "refined" });
        Assert.False(errors.HasErrors);
        Assert.Contains(errors.Warnings, w => w.Owner == "refined" && w.Message.Contains("not installed"));
        Assert.Equal(new[] { "kept" }, order.Select(m => m.Id));
        kit.Mod("needy", extra: Deps("<Requires id=\"refined\"/>"));
        Assert.True(LoadOrder.Resolve(kit.Catalog(), new[] { "needy", "refined" }).Errors.HasErrors);
    }

    [Fact]
    public void ErrorsNameBothMods()
    {
        kit.Mod("a", extra: Deps("<Requires id=\"b\" version=\"^2\"/>"));
        kit.Mod("b", "1.4.0");
        kit.Mod("c", extra: Deps("<Incompatible id=\"a\"/>"));
        kit.Mod("d", extra: Deps("<Requires id=\"nowhere\"/>"));
        kit.Mod("e", extra: "<Engine min=\"2.0\"/>");
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "a", "b", "c", "d", "e" });
        Assert.Empty(order);
        Assert.Contains(errors.Texts(), e => e.Contains("[a] requires b ^2, but b 1.4.0 is enabled"));
        Assert.Contains(errors.Texts(), e => e.Contains("[c] is incompatible with a 1.0.0"));
        Assert.Contains(errors.Texts(), e => e.Contains("requires nowhere") && e.Contains("not installed"));
        Assert.Contains(errors.Texts(), e => e.Contains("[e] needs engine"));
        Assert.Equal(new[] { "a", "c", "d", "e" }, errors.Select(e => e.Owner).Distinct().Order(StringComparer.Ordinal));
    }

    [Fact]
    public void ACycleIsRefused()
    {
        kit.Mod("a", extra: Deps("<Requires id=\"b\"/>"));
        kit.Mod("b", extra: Deps("<Requires id=\"a\"/>"));
        var (_, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "a", "b" });
        Assert.Contains(errors.Texts(), e => e.Contains("cycle: a, b"));
    }

    [Fact]
    public void CatalogProblemsDoNotStopOtherMods()
    {
        kit.Mod("good");
        var bad = Path.Combine(kit.ModsFolder, "broken");
        Directory.CreateDirectory(bad);
        File.WriteAllText(Path.Combine(bad, "mod.xml"), "<Mod id=\"Bad Id\" version=\"1\"/>");
        kit.Mod("good", folder: "good-copy");
        var catalog = kit.Catalog();
        Assert.NotNull(catalog.Find("good"));
        Assert.Contains(catalog.Problems.Texts(), p => p.Contains("may only use"));
        Assert.Contains(catalog.Problems.Texts(), p => p.Contains("second mod with the id \"good\""));
    }

    [Fact]
    public void ZipModsAreFound()
    {
        var zip = Path.Combine(kit.ModsFolder, "zipped.zip");
        using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
        using (var w = new StreamWriter(z.CreateEntry("mod.xml").Open()))
            w.Write("<Mod id=\"zipped\" version=\"2.1.0\"/>");
        Assert.Equal("2.1.0", kit.Catalog().Find("zipped")!.Manifest.Version.ToString());
    }

    [Fact]
    public void AFolderNamedLikeADottedIdIsNoProblem()
    {
        kit.Mod("core.mainmenu");
        kit.Mod("tools.thing", folder: "tools");
        var catalog = kit.Catalog();
        Assert.DoesNotContain(catalog.Problems.Texts(), p => p.Contains("core.mainmenu"));
        Assert.Contains(catalog.Problems.Texts(), p => p.Contains("the folder is named \"tools\" but the mod's id is \"tools.thing\""));
    }

    [Fact]
    public void ModsOnByDefaultAreListedOnlyWhenSwitchedOff()
    {
        kit.Mod("core.menu", extra: "<EnabledByDefault>true</EnabledByDefault>");
        kit.Mod("core.lobby", extra: "<EnabledByDefault>true</EnabledByDefault>");
        kit.Mod("extra");
        var catalog = kit.Catalog();
        var folder = Path.Combine(kit.Root, "profiles");
        var p = ModProfile.Load(folder);
        Assert.Equal(new[] { "core.lobby", "core.menu" }, p.EnabledIn(catalog).Order());
        p.SetEnabled(new[] { "core.menu", "extra" }, catalog);
        Assert.True(p.TrySave());
        var again = ModProfile.Load(folder);
        Assert.Equal(new[] { "extra" }, again.Enabled);
        Assert.Equal(new[] { "core.lobby" }, again.Disabled);
        Assert.Equal(new[] { "core.menu", "extra" }, again.EnabledIn(catalog).Order());
    }

    [Fact]
    public void ProfilesKeepTheEnabledMods()
    {
        var folder = Path.Combine(kit.Root, "profiles");
        var p = ModProfile.Load(folder);
        p.SetEnabled(new[] { "b", "a", "b" });
        Assert.True(p.TrySave());
        Assert.Equal(new[] { "b", "a" }, ModProfile.Load(folder).Enabled);
    }
    /// <summary>
    /// The base game is built into the engine (2026-10-22): its built-in mods load whether enabled or not, before every
    /// other mod (even one whose id sorts first), a mod still requires them by id, and the profile never stores them,
    /// even when an old profile switched them off.
    /// </summary>
    [Fact]
    public void BuiltInModsAlwaysLoadFirstAndAreNeverStored()
    {
        var game = kit.Mod("core.game", folder: "../base-core.game");
        var builtIn = ModSource.BuiltIn(game);
        kit.Mod("aaa");
        kit.Mod("wrapper", extra: Deps("<Requires id=\"core.game\"/>"));
        var catalog = kit.Catalog(builtIn);
        Assert.Empty(catalog.Problems);
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "wrapper", "aaa" });
        Assert.Empty(errors);
        Assert.Equal(new[] { "core.game", "aaa", "wrapper" }, order.Select(m => m.Id));
        Assert.Equal(new[] { "core.game" }, LoadOrder.Resolve(catalog, Array.Empty<string>()).Order.Select(m => m.Id));

        var folder = Path.Combine(kit.Root, "profiles");
        Directory.CreateDirectory(folder);
        File.WriteAllText(Path.Combine(folder, "default.xml"), "<Profile><Disabled id=\"core.game\"/><Mod id=\"aaa\"/></Profile>");
        var p = ModProfile.Load(folder);
        Assert.Equal(new[] { "aaa", "core.game" }, p.EnabledIn(catalog).Order(StringComparer.Ordinal));
        p.SetEnabled(new[] { "core.game", "aaa" }, catalog);
        Assert.True(p.TrySave());
        var again = ModProfile.Load(folder);
        Assert.Equal(new[] { "aaa" }, again.Enabled);
        Assert.Empty(again.Disabled);
    }
}
