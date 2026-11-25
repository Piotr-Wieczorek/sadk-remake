using System.IO.Compression;
using System.Xml.Linq;
using Sadk.Convert;
using Sadk.Formats.Map;

namespace Sadk.Tests.Convert;

/// <summary>
/// A map's companions found by its internal name, as the original finds them (MapJob; <c>LoadMapEnvData</c> S 00685580,
/// <c>GameFile_LoadMap</c> S 005aa7b0): a custom map saved under another file name keeps its environment and script.
/// </summary>
public sealed class MapCompanionTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-mapjob-" + Guid.NewGuid().ToString("N"));
    string Install => Path.Combine(root, "install");
    string Output => Path.Combine(root, "out");
    const string Folder = "game/maps/Freegamemaps/";

    public MapCompanionTests()
    {
        Write("game/settings/engine.ini", System.Text.Encoding.ASCII.GetBytes("[x]\r\na=1\r\n"));
    }

    void Write(string path, byte[] bytes)
    {
        var p = Path.Combine(Install, "data", path);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllBytes(p, bytes);
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    static byte[] Map(string internalName)
    {
        var m = new S2mMap();
        m.Info.Name = internalName;
        for (int k = 0; k < 8; k++) m.Info.PlayerNames[k] = "";
        return S2mWriter.Write(m);
    }

    /// <summary>
    /// A <c>.bin</c> without local environments: skydome index, light heading and elevation, then 12 floats, then the
    /// sphere count 0.
    /// </summary>
    static byte[] Environment(int skydome)
    {
        var b = new byte[64];
        BitConverter.GetBytes(skydome).CopyTo(b, 0);
        BitConverter.GetBytes(45).CopyTo(b, 4);
        BitConverter.GetBytes(30).CopyTo(b, 8);
        for (int i = 0; i < 12; i++) BitConverter.GetBytes(0.25f).CopyTo(b, 12 + 4 * i);
        return b;
    }

    ZipArchive Package(string name) => ZipFile.OpenRead(Path.Combine(Output, "data/maps", name + ".sadkmap"));

    static int? Skydome(ZipArchive package) =>
        package.GetEntry("world/environment.xml") is { } e ? (int)XDocument.Load(e.Open()).Root!.Attribute("skydomeindex")! : null;

    [Fact]
    public async Task ACustomMapFindsItsEnvironmentAndScriptByItsInternalName()
    {
        // the editor's export: the map under the chosen file name, the environment under the map's internal name
        Write(Folder + "Custom_v2.s2m", Map("Bar"));
        Write(Folder + "Bar.bin", Environment(3));
        Write(Folder + "Bar.lua", System.Text.Encoding.ASCII.GetBytes("x = 1\r\n"));
        Write(Folder + "Bar_1intro.lua", System.Text.Encoding.ASCII.GetBytes("y = 2\r\n"));
        // named after the file: the original does not read it
        Write(Folder + "Custom_v2.bin", Environment(7));

        var result = await Converter.RunAsync(Installation.Open(Install), Output);
        using (var package = Package("Bar"))
        {
            Assert.Equal(3, Skydome(package));
            Assert.NotNull(package.GetEntry("script/Bar.lua"));
            Assert.NotNull(package.GetEntry("script/Bar_1intro.lua"));
        }
        Assert.Contains($"{Folder}Custom_v2.bin (game/maps/Freegamemaps/Custom_v2.s2m: Bar)", File.ReadAllText(Path.Combine(Output, "report.md")));
        // the environment named after the internal name goes with the maps: not listed as unconverted
        var planned = new ConversionReport();
        Converter.Plan(Installation.Open(Install), planned);
        Assert.DoesNotContain($"{Folder}Bar.bin", planned.Format());

        // the environment is a dependency of the map: a change makes the map stale
        Write(Folder + "Bar.bin", Environment(5));
        var check = StartCheck.Run(Installation.Open(Install), Output);
        Assert.Contains($"map:{Folder}Custom_v2.s2m", check.JobsToRun);
        await Converter.RunAsync(Installation.Open(Install), Output, check.JobsToRun);
        using (var package = Package("Bar")) Assert.Equal(5, Skydome(package));
    }

    [Fact]
    public async Task AnEnvironmentNameTwiceBelowDataIsNotFound()
    {
        // the environment is asked for without a folder: of two files of that name the original takes neither
        Write(Folder + "Bar.s2m", Map("Bar"));
        Write(Folder + "Bar.bin", Environment(3));
        Write("game/settings/Bar.bin", Environment(4));
        await Converter.RunAsync(Installation.Open(Install), Output);
        using var package = Package("Bar");
        Assert.Null(Skydome(package));
    }

    [Fact]
    public async Task AnInternalNameWithADotIsCutForItsEnvironment()
    {
        // S 00685580 cuts the name before its last '.': "Spiral v1.2" asks for "Spiral v1.bin"
        Write(Folder + "Spiral.s2m", Map("Spiral v1.2"));
        Write(Folder + "Spiral v1.bin", Environment(6));
        await Converter.RunAsync(Installation.Open(Install), Output);
        using var package = Package("Spiral v1.2");
        Assert.Equal(6, Skydome(package));
    }
}
