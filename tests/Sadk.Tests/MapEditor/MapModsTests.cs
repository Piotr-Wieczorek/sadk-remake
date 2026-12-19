using System.IO.Compression;
using System.Text;
using Core.MapEditor;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Mods;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The editor's side of the mods in a map (docs/remake/map-editor.md §6.1): packing an installed mod, the choices of "Mods of this map",
/// what they leave of the package, and the author's own code.
/// </summary>
public sealed class MapModsTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    const string Sources = "<Assemblies><SimulationSources name=\"Well\">src/</SimulationSources></Assemblies>";

    string Well(string version = "1.2.0", string extra = "")
    {
        var dir = kit.Mod("well", version, Sources + extra);
        kit.File(dir, "src/Entry.cs", "namespace Well;\npublic sealed class Entry : Sadk.Engine.Mods.IMod { public void OnLoad(Sadk.Engine.Mods.ModContext ctx) { } }\n");
        return dir;
    }

    static List<string> FilesIn(byte[] zip)
    {
        using var z = new ZipArchive(new MemoryStream(zip));
        return z.Entries.Select(e => e.FullName).ToList();
    }

    static byte[] Package(MapMods mods, string attributes = "")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Add(string path, byte[] bytes)
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(bytes);
            }
            Add("map.xml", Encoding.UTF8.GetBytes($"<Map name=\"valley\" {attributes}>{mods.RequiredXml()}</Map>"));
            foreach (var (path, bytes) in mods.Files) Add(path, bytes);
        }
        return ms.ToArray();
    }

    InstalledMods Installed(params string[] enabled) => new(kit.Catalog(), enabled, "");

    static ModsPlan Plan(InstalledMods installed, MapMods? mods = null, params MapContentRow[] uses) => new(mods ?? MapMods.None, installed, uses);

    // ── Packing ──────────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AModIsPackedAsItsReleaseAndAlwaysToTheSameBytes()
    {
        var dir = Well();
        foreach (var f in new[] { "assets/textures/b.png", "assets/textures/A.png", "obj/Well.AssemblyInfo.cs", "src/obj/x.cs", "src/bin/Debug/Well.dll", "bin/Well.dll", "bin/Well.pdb",
            "bin/Helper.dll", ".vs/state", "src/.editorconfig", "Well.csproj", "Well.sln", "readme.md" })
            kit.File(dir, f, f);
        var mod = kit.Catalog().Find("well")!;
        var zip = ModPack.Pack(mod);
        var hash = mod.ContentHash;
        Assert.Equal(new[] { "assets/textures/A.png", "assets/textures/b.png", "bin/Helper.dll", "mod.xml", "readme.md", "src/Entry.cs" }, FilesIn(zip));
        foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) File.SetLastWriteTimeUtc(f, DateTime.UtcNow.AddDays(-3));
        Assert.Equal(zip, ModPack.Pack(kit.Catalog().Find("well")!));
        // a mod installed as a zip packs to the same bytes as its folder, and the copy is the same mod to a match
        Directory.Delete(dir, true);
        File.WriteAllBytes(Path.Combine(kit.ModsFolder, "well.zip"), zip);
        var zipped = kit.Catalog().Find("well")!;
        Assert.Equal(zip, ModPack.Pack(zipped));
        Assert.Equal(hash, zipped.ContentHash);
    }

    [Fact]
    public void ABuiltModKeepsItsAssemblies()
    {
        var dir = kit.Mod("mill", "1.0.0", "<Assemblies><Simulation>bin/Mill.dll</Simulation></Assemblies>");
        foreach (var f in new[] { "bin/Mill.dll", "bin/Mill.pdb", "bin/Mill.xml", "obj/Mill.dll" }) kit.File(dir, f, f);
        Assert.Equal(new[] { "bin/Mill.dll", "bin/Mill.pdb", "bin/Mill.xml", "mod.xml" }, FilesIn(ModPack.Pack(kit.Catalog().Find("mill")!)));
    }

    // ── The choices ──────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void ACarriedModBringsWhatItRequiresAndAForbiddenOneIsRequired()
    {
        Well(extra: "<Dependencies><Requires id=\"core.game\"/><Requires id=\"herbs\"/><Requires id=\"rope\"/></Dependencies>");
        kit.Mod("herbs");
        kit.Mod("rope", extra: "<Transfer>forbidden</Transfer>");
        kit.Mod("other");
        var plan = Plan(Installed("well", "herbs", "rope"), null, new MapContentRow("building", 1, "well.well", "well.well", "well", 2));
        Assert.Equal(new[] { "well", "herbs", "rope" }, plan.Rows.Select(r => r.Id));   // the mod on the map first; one that is not loaded is not there
        Assert.True(plan.Row("well").Offered);
        Assert.Equal(new[] { "herbs", "rope" }, plan.Choose("well", MapModUse.Carried));
        Assert.Equal(new[] { MapModUse.Carried, MapModUse.Carried, MapModUse.Required }, new[] { "well", "herbs", "rope" }.Select(plan.Result.UseOf));
        Assert.False(plan.Row("rope").CanCarry);
        Assert.Equal(new[] { "well", "herbs" }, plan.Packed.OrderDescending());
        Assert.Equal("<RequiredMods><Mod id=\"herbs\" version=\"^1.0.0\" /><Mod id=\"rope\" version=\"^1.0.0\" /><Mod id=\"well\" version=\"^1.2.0\" /></RequiredMods>",
            plan.Result.RequiredXml().ToString(System.Xml.Linq.SaveOptions.DisableFormatting));
        // the game reads the same from the package
        var brings = MapBrings.OfPackage("maps/valley.sadkmap", Package(plan.Result));
        Assert.Empty(brings.Problems);
        Assert.Equal((2, "rope"), (brings.Mods.Count, Assert.Single(brings.Required).Id));
        Assert.True(brings.Mods[1].Accepts.Contains(SemVer.Parse("1.9.0")));
    }

    /// <summary>
    /// Add from file…: a mod the author has only as a zip comes with the map as the zip holds it, its code the author's own, an
    /// installed one of its id used instead only in its own version, the mods it requires that the author has come along; the map
    /// then loads it without installing it or changing the player's mods; a zip without <c>mod.xml</c> at its top is refused.
    /// </summary>
    [Fact]
    public void AModFromAZipComesWithTheMapWithoutBeingInstalled()
    {
        var dir = Well(extra: "<Dependencies><Requires id=\"herbs\"/></Dependencies>");
        var zip = ModPack.Pack(kit.Catalog().Find("well")!);
        Directory.Delete(dir, true);
        kit.Mod("herbs");
        var installed = Installed("herbs");
        var plan = Plan(installed);
        var mod = ModsPlan.ReadFile("well-1.2.0.zip", zip);
        Assert.Equal(("well", "1.2.0"), (mod.Id, mod.Manifest.Version.ToString()));
        Assert.Equal(new[] { "herbs" }, plan.AddFile(mod));
        var row = plan.Row("well");
        Assert.Equal((MapModUse.Carried, true, "=1.2.0"), (row.Use, row.Installed is null, row.Accepts.Text));
        Assert.Equal(zip, plan.Result.Files["mods/well.zip"]);
        Assert.Equal(new[] { "well", "herbs" }, plan.Packed.OrderDescending());
        // the map's set has it as the map's copy, the player's own mods as they were
        var set = MapModSet.For(plan.Result.Brings, installed.Catalog, installed.Enabled, withCode: true);
        Assert.Empty(set.Missing);
        Assert.Contains(set.Enabled, id => id == "well");
        Assert.Equal(ModOrigin.Map, set.Catalog.Find("well")!.Origin);
        Assert.Null(installed.Catalog.Find("well"));
        Assert.Equal(new[] { "herbs" }, installed.Enabled);

        using var ms = new MemoryStream();
        using (var bad = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        using (var s = bad.CreateEntry("well/mod.xml").Open()) s.Write(Encoding.UTF8.GetBytes("<Mod id=\"well\" version=\"1.0.0\"/>"));
        Assert.Throws<InvalidDataException>(() => ModsPlan.ReadFile("nested.zip", ms.ToArray()));
        Assert.Throws<InvalidDataException>(() => ModsPlan.ReadFile("text.zip", Encoding.UTF8.GetBytes("not a zip")));
    }

    [Fact]
    public void ACopyOfAModNobodyHasStaysAndAnInstalledOneReplacesItOnlyWhenAsked()
    {
        var dir = Well();
        var made = Plan(Installed("well"));
        made.Choose("well", MapModUse.Carried);
        var read = MapMods.Read(Package(made.Result));
        Assert.True(read.Same(made.Result));
        Directory.Delete(dir, true);
        kit.Mod("other");
        var plan = Plan(Installed("other"), read);
        var row = plan.Row("well");
        Assert.Equal((MapModUse.Carried, true, true), (row.Use, row.Installed is null, row.CanCarry));
        plan.Choose("other", MapModUse.Required);
        Assert.Same(read.Files["mods/well.zip"], plan.Result.Files["mods/well.zip"]);

        Well("1.3.0");
        plan = Plan(Installed(), read);
        Assert.True(plan.OtherInstalled("well"));
        Assert.Equal("1.2.0", plan.Row("well").Version.ToString());
        plan.TakeInstalled("well");
        Assert.False(plan.OtherInstalled("well"));
        Assert.Equal(("1.3.0", "^1.3.0"), (plan.Row("well").Version.ToString()!, plan.Row("well").Accepts.Text));
    }

    [Fact]
    public void AFolderOfThePackageGoesWholeAndOtherModsKeepTheirBytes()
    {
        var files = new Dictionary<string, byte[]>
        {
            ["mods/well/mod.xml"] = "<Mod id=\"well\" version=\"1.0.0\"/>"u8.ToArray(), ["mods/well/assets/a.txt"] = [1],
            ["mods/wells.zip"] = [2],   // no zip: what is not readable stays as it is
        };
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var s = zip.CreateEntry("map.xml").Open()) s.Write("<Map name=\"valley\"/>"u8);
            foreach (var (path, bytes) in files) using (var s = zip.CreateEntry(path).Open()) s.Write(bytes);
        }
        var mods = MapMods.Read(ms.ToArray());
        Assert.Equal(MapModUse.Carried, mods.UseOf("well"));
        Assert.Equal("=1.0.0", mods.RangeOf("well").Text);
        Assert.Equal(new[] { "mods/wells.zip" }, mods.Drop("well").Files.Keys);
        Assert.Equal(new[] { "mods/wells.zip" }, mods.Require("well", VersionRange.Any).Files.Keys);
    }

    [Fact]
    public void TheAcceptedVersionsAreTheRangesOfTheVersionOrTheOneBuild()
    {
        Well();
        var plan = Plan(Installed("well"));
        plan.Choose("well", MapModUse.Required);
        Assert.Equal(new[] { "^1.2.0", "~1.2.0", "=1.2.0", ">=1.2.0" }, ModsPlan.RangesOf(SemVer.Parse("1.2.0")).Select(r => r.Text));
        plan.Accept("well", VersionRange.Parse("=1.2.0"), exact: true);
        Assert.Equal(kit.Catalog().Find("well")!.ContentHash, Assert.Single(plan.Result.Rows).ContentHash);
        plan.Choose("well", MapModUse.Carried);
        Assert.Equal(("=1.2.0", ""), (plan.Row("well").Accepts.Text, plan.Row("well").ContentHash));   // the versions stay, a copy needs no build named
        plan.Choose("well", MapModUse.None);
        Assert.True(plan.Result.IsEmpty);
    }

    // ── The format, the author's code ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void AMapWithModsIsARemakeMapWhateverItsManifestSays()
    {
        Assert.Equal(MapFormat.Original, MapFormats.OfPackage(Package(MapMods.None, "originalClients=\"true\"")));
        Assert.Equal(MapFormat.Remake, MapFormats.OfPackage(Package(MapMods.None.Require("well", VersionRange.Any), "originalClients=\"true\"")));
    }

    [Fact]
    public void TheAuthorsOwnModIsNotAskedAboutAndAnothersIs()
    {
        Well();
        var plan = Plan(Installed("well"));
        plan.Choose("well", MapModUse.Carried);
        var map = MapBrings.OfPackage("maps/valley.sadkmap", Package(plan.Result));
        var trust = new MapCodeTrust();
        Assert.False(trust.Covers(map));
        trust.Add(plan.Result.Carried("well")!.Source);
        Assert.True(trust.Covers(map));

        // allowed with the installed mod in use and without it, on this computer alone
        var gate = new MapGate(new VirtualFileSystem(), MapConsents.Load(kit.Root)) { Installed = () => Installed("well") };
        Assert.True(gate.Allowed(map));   // the author's own copy runs: nothing to ask
        Assert.True(gate.AllowOwn(map));
        Assert.True(File.Exists(Path.Combine(kit.Root, MapConsents.FileName)));
        var later = new MapGate(new VirtualFileSystem(), MapConsents.Load(kit.Root));
        Assert.True(later.Allowed(map));

        // another's code beside it: not known, so it is asked about
        kit.File(Path.Combine(kit.ModsFolder, "well"), "src/More.cs", "class More { }");
        var theirs = Plan(Installed("well"));
        theirs.Choose("well", MapModUse.Carried);
        var other = MapBrings.OfPackage("maps/valley.sadkmap", Package(theirs.Result));
        Assert.False(trust.Covers(other));
        Assert.False(later.Allowed(other));
    }
}
