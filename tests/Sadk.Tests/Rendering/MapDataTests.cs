using System.IO.Compression;
using System.Text;
using Core.Game;
using Core.Game.Rendering;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Data;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;
using Sadk.Formats.Settings;
using Sadk.Tests.Base;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Rendering;

/// <summary>
/// <see cref="MapData.Load"/>: package optional when a pre-parsed map is supplied (such as an original save whose map
/// name is <c>&lt;invalid&gt;</c>), <see cref="FileNotFoundException"/> when no package exists and no map was parsed, and
/// full package, environment, and <c>assets/</c> VFS layer loading and disposal when a <c>.sadkmap</c> exists.
/// </summary>
public sealed class MapDataTests
{
    const string GraphicsXml = """
        <Graphics>
          <Map scaling="1.5 0.001 1.3" />
        </Graphics>
        """;

    const string LocalEnvironmentXml = """
        <Root>
          <Enviroment skydomeindex="2" lightheading="45" lightelevation="30"
                      background="0.1 0.2 0.3" lightambient="0.4 0.5 0.6"
                      lightcolor="0.7 0.8 0.9" shadowIntensity="0.5" fog="100 200" />
        </Root>
        """;

    static ZipLayer ZipLayerOf(string name, params (string Path, byte[] Bytes)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, bytes) in files)
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(bytes);
            }
        return new ZipLayer(name, ms.ToArray());
    }

    static byte[] ZipBytes(params (string Path, byte[] Bytes)[] files)
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (path, bytes) in files)
            {
                using var s = zip.CreateEntry(path).Open();
                s.Write(bytes);
            }
        return ms.ToArray();
    }

    static S2mMap SyntheticMap()
    {
        const int w = 4, h = 4;
        const int vw = 4 * w + 1, vh = 4 * h + 1;
        const int cells = w * h;
        return new S2mMap
        {
            Width = w,
            Height = h,
            VertexWidth = vw,
            VertexHeight = vh,
            Heights = new int[vw * vh],
            Patterns = new int[cells],
            GridStates = new uint[cells],
            GroundResources = new GroundResource[cells],
            Territory = new int[cells],
            Exploration = Enumerable.Range(0, 8).Select(_ => new byte[cells]).ToArray(),
            Continent = new int[cells],
            Info = new MapInfo
            {
                Name = "synthetic",
                Width = w,
                Height = h,
                Guid = new byte[16],
                PlayerNames = Enumerable.Repeat("", 8).ToArray(),
            },
        };
    }

    static RenderContext CreateRenderContext(VirtualFileSystem vfs, Sadk.Engine.Registry.Registry? registry = null)
    {
        registry ??= new Sadk.Engine.Registry.Registry();
        return new RenderContext(vfs, new AssetCache(vfs, new AssetLoaders()), registry, null);
    }

    static VirtualFileSystem CreateBaseVfs(params (string Path, byte[] Bytes)[] extraInstallFiles)
    {
        var files = new List<(string Path, byte[] Bytes)>
        {
            ("game/settings/graphics.xml", Encoding.UTF8.GetBytes(GraphicsXml)),
            ("game/settings/local_enviroment.xml", Encoding.UTF8.GetBytes(LocalEnvironmentXml)),
        };
        files.AddRange(extraInstallFiles);
        var vfs = new VirtualFileSystem();
        vfs.Mount(ZipLayerOf("install", files.ToArray()));
        return vfs;
    }

    static byte[] SyntheticMapPackageBytes(EnvData mapEnv)
    {
        var s2mBytes = S2mWriter.Write(SyntheticMap());
        var envXml = mapEnv.ToXml().ToString();
        return ZipBytes(
            ("map.xml", Encoding.UTF8.GetBytes("<Map name=\"testmap\" />")),
            ("world/testmap.s2m", s2mBytes),
            ("world/environment.xml", Encoding.UTF8.GetBytes(envXml)),
            ("assets/game/marker.txt", Encoding.UTF8.GetBytes("per-map asset")));
    }

    static EnvData DistinctMapEnvironment() => new()
    {
        Skydome = 5,
        Heading = 120,
        Elevation = 60,
        Background = new[] { 0.8f, 0.7f, 0.6f },
        Ambient = new[] { 0.2f, 0.3f, 0.4f },
        LightColor = new[] { 0.9f, 0.9f, 1.0f },
        ShadowIntensity = 0.75f,
        Fog = new[] { 250f, 500f },
    };

    [Fact]
    public void LoadWithoutPackageSucceedsWhenParsedMapIsGiven()
    {
        using var vfs = CreateBaseVfs();
        var rc = CreateRenderContext(vfs);
        var parsed = SyntheticMap();
        int layersBefore = vfs.Layers.Count;

        using var data = MapData.Load(rc, "maps/<invalid>.sadkmap", parsed);

        Assert.Null(data.Package);
        Assert.Equal("maps/<invalid>.sadkmap", data.Path);
        Assert.Same(parsed, data.Map);
        Assert.NotNull(data.Settings.DefaultEnvironment);
        Assert.Same(data.Settings.DefaultEnvironment, data.Environment);
        Assert.Contains("no map package maps/<invalid>.sadkmap: the default environment of local_enviroment.xml", data.Log);
        Assert.Equal(layersBefore, vfs.Layers.Count);

        data.Dispose();
        Assert.Equal(layersBefore, vfs.Layers.Count);
    }

    [Fact]
    public void LoadWithoutPackageThrowsFileNotFoundWhenParsedMapIsNull()
    {
        using var vfs = CreateBaseVfs();
        var rc = CreateRenderContext(vfs);

        Assert.Throws<FileNotFoundException>(() => MapData.Load(rc, "maps/<invalid>.sadkmap"));
    }

    [Fact]
    public void LoadWithPackageParsesMapLoadsEnvironmentAndMountsAssets()
    {
        var mapEnv = DistinctMapEnvironment();
        using var vfs = CreateBaseVfs(("maps/testmap.sadkmap", SyntheticMapPackageBytes(mapEnv)));
        var rc = CreateRenderContext(vfs);
        int layersBefore = vfs.Layers.Count;

        using (var data = MapData.Load(rc, "testmap"))
        {
            Assert.NotNull(data.Package);
            Assert.Equal("maps/testmap.sadkmap", data.Path);
            Assert.Equal(4, data.Map.Width);
            Assert.Equal(4, data.Map.Height);
            Assert.NotNull(data.Environment);
            Assert.NotSame(data.Settings.DefaultEnvironment, data.Environment);
            Assert.Equal(5, data.Environment.Skydome);
            Assert.Equal(120, data.Environment.Heading);
            Assert.Equal(new[] { 250f, 500f }, data.Environment.Fog);
            Assert.Equal(layersBefore + 1, vfs.Layers.Count);
            var marker = vfs.Find("game/marker.txt");
            Assert.NotNull(marker);
            Assert.Equal("per-map asset", Encoding.UTF8.GetString(vfs.ReadAllBytes(marker)));
        }

        Assert.Equal(layersBefore, vfs.Layers.Count);
        Assert.Null(vfs.Find("game/marker.txt"));
    }

    [Fact]
    public void LoadWithPackageAndParsedMapStillLoadsPackageEnvironmentAndMountsAssets()
    {
        var mapEnv = DistinctMapEnvironment();
        using var vfs = CreateBaseVfs(("maps/testmap.sadkmap", SyntheticMapPackageBytes(mapEnv)));
        var rc = CreateRenderContext(vfs);
        var parsed = SyntheticMap();
        int layersBefore = vfs.Layers.Count;

        using (var data = MapData.Load(rc, "maps/testmap.sadkmap", parsed))
        {
            Assert.NotNull(data.Package);
            Assert.Equal("maps/testmap.sadkmap", data.Path);
            Assert.Same(parsed, data.Map);
            Assert.NotNull(data.Environment);
            Assert.NotSame(data.Settings.DefaultEnvironment, data.Environment);
            Assert.Equal(5, data.Environment.Skydome);
            Assert.Equal(120, data.Environment.Heading);
            Assert.Equal(layersBefore + 1, vfs.Layers.Count);
            Assert.NotNull(vfs.Find("game/marker.txt"));
        }

        Assert.Equal(layersBefore, vfs.Layers.Count);
        Assert.Null(vfs.Find("game/marker.txt"));
    }

    [Fact]
    public void OriginalSaveWithInvalidMapNameLoadsThroughMapDataLoad()
    {
        if (TestPaths.Conversion(withMaps: false) is not { } conversion) return;
        if (OriginalSaveTests.Folder is not { } savesFolder) return;
        var savePath = Path.Combine(savesFolder, "MPSaveTest-Start.aav");
        if (!File.Exists(savePath)) return;

        using var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        var db = new PropertyDatabase(registry, "core.game");
        var library = new PropertiesLibrary();
        library.Attach(db);
        CoreGameDataStage.Define(db, vfs, new ModLog("core.game", _ => { }), new MoonSharpPropertyHost(library));
        registry.Freeze();

        var save = SaveGame.ReadFile(savePath, registry);
        var world = World.Load(SimKit.Catalog(SimKit.CoreGame), registry, save);
        var mapRef = save.LoadSetup.Map ?? new MapRef("maps/" + save.Map.Info.Name + ".sadkmap", "");
        Assert.Equal("maps/<invalid>.sadkmap", mapRef.Path);

        var rc = CreateRenderContext(vfs, registry);
        int layersBefore = vfs.Layers.Count;
        using var data = MapData.Load(rc, mapRef.Path, save.Map);

        Assert.Null(data.Package);
        Assert.Equal("maps/<invalid>.sadkmap", data.Path);
        Assert.NotNull(data.Environment);
        Assert.Same(data.Settings.DefaultEnvironment, data.Environment);
        Assert.Contains("no map package maps/<invalid>.sadkmap: the default environment of local_enviroment.xml", data.Log);
        Assert.Equal(layersBefore, vfs.Layers.Count);
    }
}
