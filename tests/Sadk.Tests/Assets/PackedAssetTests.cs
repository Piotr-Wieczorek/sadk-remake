using System.IO.Compression;
using Sadk.Engine.Assets;

namespace Sadk.Tests.Assets;

/// <summary>
/// A folder named like a packed asset lays its files over the asset's contents (docs/remake/assets.md §5.6).
/// </summary>
public sealed class PackedAssetTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-packed-" + Guid.NewGuid().ToString("N"));

    public PackedAssetTests()
    {
        var maps = Path.Combine(root, "install", "maps");
        Directory.CreateDirectory(maps);
        using var zip = ZipFile.Open(Path.Combine(maps, "MP_2P_steinfjord.sadkmap"), ZipArchiveMode.Create);
        void Put(string path, string text) { using var w = new StreamWriter(zip.CreateEntry(path).Open()); w.Write(text); }
        Put("map.xml", "<Map name=\"MP_2P_steinfjord\"/>");
        Put("locale/de/map.txt", "title\tSteinfjord\r\n");
        Put("assets/game/sky.txt", "sky\tmap\r\n");
    }

    void Write(string layer, string path, string text)
    {
        var p = Path.Combine(root, layer, path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, text);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    string Read(VirtualFileSystem vfs, string path) => System.Text.Encoding.UTF8.GetString(vfs.ReadAllBytes(vfs.Find(path)!));

    [Fact]
    public void AFolderNamedLikeThePackageShadowsAndAdds()
    {
        Write("mod-a", "maps/MP_2P_steinfjord.sadkmap/locale/en/map.txt", "title\tStone fjord\r\n");
        Write("mod-a", "maps/MP_2P_steinfjord.sadkmap/locale/de/map.txt", "title\tSteinfjord (A)\r\n");
        Write("mod-b", "maps/MP_2P_steinfjord.sadkmap/locale/de/map.txt", "title\tSteinfjord (B)\r\n");
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(root, "install")));
        vfs.Mount(new DirectoryLayer("mod:a", Path.Combine(root, "mod-a")));
        vfs.Mount(new DirectoryLayer("mod:b", Path.Combine(root, "mod-b")));
        var package = vfs.Resolve("maps/MP_2P_steinfjord.sadkmap", AssetKinds.Map)!;
        using var map = MapPackage.Open(vfs, package);
        Assert.Equal("MP_2P_steinfjord", map.Name);
        Assert.Equal("title\tStone fjord\r\n", Read(map.Files, "locale/en/map.txt"));        // added by mod a
        Assert.Equal("title\tSteinfjord (B)\r\n", Read(map.Files, "locale/de/map.txt"));     // shadowed, the later mod wins
        Assert.Equal(new[] { "install:maps/MP_2P_steinfjord.sadkmap", "mod:a:maps/MP_2P_steinfjord.sadkmap/", "mod:b:maps/MP_2P_steinfjord.sadkmap/" },
            map.Files.Layers.Select(l => l.Name));
    }

    [Fact]
    public void ThePackagesAssetsBecomeALayerOverlaysIncluded()
    {
        Write("mod-a", "maps/MP_2P_steinfjord.sadkmap/assets/game/extra.txt", "x\ty\r\n");
        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(root, "install")));
        vfs.Mount(new DirectoryLayer("mod:a", Path.Combine(root, "mod-a")));
        using var map = MapPackage.Open(vfs, vfs.Resolve("maps/MP_2P_steinfjord", AssetKinds.Map)!);
        var layer = map.AssetsLayer();
        vfs.Mount(layer);
        Assert.Equal("sky\tmap\r\n", Read(vfs, "game/sky.txt"));
        Assert.Equal("x\ty\r\n", Read(vfs, "game/extra.txt"));
        vfs.Unmount(layer);
        Assert.Null(vfs.Find("game/sky.txt"));
    }
}
