using Sadk.Engine.Assets;

namespace Sadk.Tests.Assets;

public sealed class VirtualFileSystemTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-vfs-" + Guid.NewGuid().ToString("N"));

    string Layer(string name, params string[] files)
    {
        var dir = Path.Combine(root, name);
        foreach (var f in files)
        {
            var p = Path.Combine(dir, f);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, name + ":" + f);
        }
        Directory.CreateDirectory(dir);
        return dir;
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    [Theory]
    [InlineData(@"[data]\Buildings\X.kex", "game/Buildings/X.kex")]
    [InlineData(@" [DATA]/map//x.dds", "game/map/x.dds")]
    [InlineData("game//a/./b.dds", "game/a/b.dds")]
    [InlineData("data/data.lua", "data/data.lua")]
    [InlineData("/game/a.txt", "game/a.txt")]
    public void Normalizes(string input, string expected) => Assert.Equal(expected, LogicalPath.Normalize(input));

    [Fact]
    public void RefusesParentSegments() => Assert.Throws<ArgumentException>(() => LogicalPath.Normalize("game/../x"));

    [Fact]
    public void PfxJsonCountsAsOneExtension()
    {
        Assert.Equal(".pfx.json", LogicalPath.Extension("game/scripts/effects/Fire.PFX.json"));
        Assert.Equal("game/scripts/effects/Fire", LogicalPath.WithoutExtension("game/scripts/effects/Fire.pfx.json"));
    }

    [Fact]
    public void HigherLayerShadowsWhateverItsExtension()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Layer("install", "game/b/House.dds", "game/b/House.kex")));
        vfs.Mount(new DirectoryLayer("mod:pack", Layer("mod", "game/b/house.png")));
        var tex = vfs.Resolve(@"[data]\b\HOUSE.tga", AssetKinds.Texture);
        Assert.Equal("mod:pack", tex!.Layer.Name);
        Assert.Equal("game/b/house.png", tex.Path);
        // within one layer the kind's order decides: .glb before .kex, .dds before .png
        Assert.Equal("game/b/House.kex", vfs.Resolve("game/b/house.kex", AssetKinds.Model)!.Path);
    }

    [Fact]
    public void KindOrderWithinALayer()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Layer("install", "fx/a.pfx", "fx/a.pfx.json", "t/x.png", "t/x.dds")));
        Assert.Equal("fx/a.pfx.json", vfs.Resolve("fx/a.pfx", AssetKinds.Effect)!.Path);
        Assert.Equal("t/x.dds", vfs.Resolve("t/x.tga", AssetKinds.Texture)!.Path);
    }

    [Fact]
    public void FindAllListsEveryLayerBottomToTop()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Layer("install", "game/settings/buildings.xml")));
        vfs.Mount(new DirectoryLayer("mod:a", Layer("a", "game/settings/Buildings.xml")));
        Assert.Equal(new[] { "install", "mod:a" }, vfs.FindAll("game/settings/buildings.xml").Select(e => e.Layer.Name));
    }

    [Fact]
    public void EnumerateGivesOneEntryPerStem()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Layer("install", "t/a.dds", "t/b.tga")));
        vfs.Mount(new DirectoryLayer("mod", Layer("mod", "t/a.png")));
        var all = vfs.Enumerate(AssetKinds.Texture).ToList();
        Assert.Equal(2, all.Count);
        Assert.Equal("mod", all.Single(e => e.Path.StartsWith("t/a")).Layer.Name);
    }

    [Fact]
    public void CacheReleasesWhatAnUnmountedLayerProvided()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Layer("install", "game/x.txt")));
        var map = new DirectoryLayer("map:m", Layer("map", "maps/m/y.txt"));
        vfs.Mount(map);
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var cache = new AssetCache(vfs, loaders);
        cache.Load<TextTableAsset>("game/x.txt", AssetKinds.TextTable);
        cache.Load<TextTableAsset>("maps/m/y.txt", AssetKinds.TextTable);
        Assert.Equal(2, cache.Count);
        vfs.Unmount(map);
        Assert.Equal(1, cache.Count);
        Assert.Throws<AssetLoadException>(() => cache.Load<TextTableAsset>("maps/m/y.txt", AssetKinds.TextTable));
    }

    [Fact]
    public void CacheReleasesWhatAMountedLayerShadows()
    {
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Layer("install", "game/x.txt", "game/y.txt")));
        var loaders = new AssetLoaders();
        CoreLoaders.Register(loaders);
        var cache = new AssetCache(vfs, loaders);
        var before = cache.Load<TextTableAsset>("game/x.txt", AssetKinds.TextTable);
        cache.Load<TextTableAsset>("game/y.txt", AssetKinds.TextTable);
        var mounted = new List<string>();
        vfs.Mounted += l => mounted.Add(l.Name);
        vfs.Mount(new DirectoryLayer("mod:a", Layer("mod", "game/X.txt")));
        Assert.Equal(new[] { "mod:a" }, mounted);
        Assert.Equal(1, cache.Count);
        Assert.NotSame(before, cache.Load<TextTableAsset>("game/x.txt", AssetKinds.TextTable));
    }

    [Fact]
    public void ClearIsAnnounced()
    {
        using var vfs = new VirtualFileSystem();
        var cache = new AssetCache(vfs, new AssetLoaders());
        int cleared = 0;
        cache.Cleared += () => cleared++;
        cache.Clear();
        Assert.Equal(1, cleared);
    }

    [Fact]
    public void ZipLayerReadsAFolderOfTheArchive()
    {
        var zipPath = Path.Combine(root, "m.sadkmap");
        Directory.CreateDirectory(root);
        using (var zip = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(zip.CreateEntry("assets/game/sky.txt").Open())) w.Write("a\tb");
            using (var w = new StreamWriter(zip.CreateEntry("map.xml").Open())) w.Write("<Map/>");
        }
        using var layer = new ZipLayer("map:m", zipPath, "assets");
        Assert.True(layer.TryGet("game/sky.txt", out var e));
        Assert.Equal("a\tb", System.Text.Encoding.UTF8.GetString(layer.ReadAllBytes(e)));
        Assert.False(layer.TryGet("map.xml", out _));
    }
}
