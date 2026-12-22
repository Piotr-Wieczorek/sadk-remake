using Sadk.Engine.Assets;
using Sadk.Formats.Install;
using Sadk.Formats.Settings;

namespace Sadk.Tests.Formats;

/// <summary>
/// The original's file references (<see cref="OriginalReference"/>) as each lookup reads them, over the forms the shipped data
/// writes: <c>[data]\dir\file</c>, <c>[data]/dir/file</c>, a wrong folder the bare-name rule finds, the three ramps written
/// <c>data\...</c>, logical paths and bare names. The paths are those the converter's normal-map set (<c>TextureJob</c>), the
/// render context's lookup (<c>RenderContext.Find</c>: the VFS by logical path, then the bare-name rule, then the reading below
/// <c>[data]</c>) and the settings' file lookup (<see cref="GameSettings.Resolve"/>) take.
/// </summary>
public sealed class OriginalReferenceTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "sadk-refs-" + Guid.NewGuid().ToString("N"));

    public OriginalReferenceTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    // reference → the converter's logical path (the first reading below game/), the render context's logical path (the VFS
    // lookup), the bare-name rule's request
    [Theory]
    [InlineData(@"[data]\character\meshes\bavarian_carrier_mesh.KEX", "game/character/meshes/bavarian_carrier_mesh.KEX",
                "game/character/meshes/bavarian_carrier_mesh.KEX", "character/meshes/bavarian_carrier_mesh.KEX")]
    [InlineData(@"[data]\map\transitions\transition00.dds", "game/map/transitions/transition00.dds",
                "game/map/transitions/transition00.dds", "map/transitions/transition00.dds")]
    [InlineData(@"[data]\buildings\colors.tga", "game/buildings/colors.tga", "game/buildings/colors.tga", "buildings/colors.tga")]
    [InlineData("[data]/items/GO_CatatpultAmmo.KEX", "game/items/GO_CatatpultAmmo.KEX", "game/items/GO_CatatpultAmmo.KEX",
                "items/GO_CatatpultAmmo.KEX")]
    [InlineData(@"[data]\sound\ambients\Beach.wav", "game/sound/ambients/Beach.wav", "game/sound/ambients/Beach.wav",
                "sound/ambients/Beach.wav")]
    [InlineData(@"[data]\game\scripts\mapTools\tools.lua", "game/game/scripts/mapTools/tools.lua",
                "game/game/scripts/mapTools/tools.lua", "game/scripts/mapTools/tools.lua")]
    [InlineData(@" [data]\gfx\Mousecursors_MainCursor.tga ", "game/gfx/Mousecursors_MainCursor.tga",
                "game/gfx/Mousecursors_MainCursor.tga", "gfx/Mousecursors_MainCursor.tga")]
    [InlineData(@"data\character\colormaps\skin_egypt_table.tga", "game/data/character/colormaps/skin_egypt_table.tga",
                "data/character/colormaps/skin_egypt_table.tga", "data/character/colormaps/skin_egypt_table.tga")]
    [InlineData("game/map/textures/ui_ingame3.dds", "game/game/map/textures/ui_ingame3.dds", "game/map/textures/ui_ingame3.dds",
                "game/map/textures/ui_ingame3.dds")]
    [InlineData("visuals/particles.xml", "game/visuals/particles.xml", "visuals/particles.xml", "visuals/particles.xml")]
    [InlineData("ui_ingame3.dds", "game/ui_ingame3.dds", "ui_ingame3.dds", "ui_ingame3.dds")]
    public void EachLookupReadsAReferenceAsBefore(string reference, string converter, string vfs, string bareName)
    {
        Assert.Equal(converter, OriginalReference.DataFolder + "/" + OriginalReference.Readings(reference).First());
        Assert.Equal(vfs, LogicalPath.Normalize(reference));
        Assert.Equal(bareName, OriginalReference.BelowData(reference));
        if (OriginalReference.IsBelowData(reference)) Assert.Equal(vfs, OriginalReference.ToLogical(reference));
    }

    [Theory]
    [InlineData(@"data\character\colormaps\skin_egypt_table.tga", "game/character/colormaps/skin_egypt_table.tga")]
    [InlineData(@"DATA\character\colormaps\skin_bavarian_woman_table.tga", "game/character/colormaps/skin_bavarian_woman_table.tga")]
    [InlineData("data/character/x.tga", "game/character/x.tga")]
    [InlineData(@"[data]\character\x.tga", null)]
    [InlineData("data.lua", null)]
    [InlineData("game/data/x.tga", null)]
    public void OnlyAReferenceWrittenDataIsReadBelowData(string reference, string? logical)
    {
        Assert.Equal(logical, OriginalReference.WithDataPrefix(reference) is { } below ? OriginalReference.ToLogical(below) : null);
        Assert.Equal(logical is null ? 1 : 2, OriginalReference.Readings(reference).Count());
    }

    [Fact]
    public void TheSettingsFindTheFileBelowGameDataWhateverItsCase()
    {
        foreach (var f in new[] { "Buildings/Colors.TGA", "character/colormaps/skin_egypt_table.tga", "map/x.dds" })
        {
            var p = Path.Combine(dir, f);
            Directory.CreateDirectory(Path.GetDirectoryName(p)!);
            File.WriteAllText(p, f);
        }
        var s = GameSettings.Load(_ => null, dir);
        string At(string f) => Path.Combine(dir, f.Replace('/', Path.DirectorySeparatorChar));
        // a found file's path opens it: on a file system that matches names without regard to case (Windows) it may keep the
        // asked case, elsewhere it has the file's own
        void Found(string file, string asked)
        {
            var path = s.Resolve(asked);
            Assert.Equal(At(file), path, ignoreCase: true);
            Assert.Equal(file, File.ReadAllText(path));
        }
        Found("map/x.dds", @"[data]\map\x.dds");
        Found("map/x.dds", "[data]/map/x.dds");
        Found("Buildings/Colors.TGA", GameSettings.DefaultBuildingColorMap);
        Found("character/colormaps/skin_egypt_table.tga", @"data\character\colormaps\skin_egypt_table.tga");
        Assert.Equal(At("items/missing.KEX"), s.Resolve("[data]/items/missing.KEX"));
        Assert.Equal(At("character/missing.tga"), s.Resolve(@"data\character\missing.tga"));
    }
}
