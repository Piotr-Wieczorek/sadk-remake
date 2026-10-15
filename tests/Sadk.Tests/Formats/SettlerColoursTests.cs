using Sadk.Formats.Settings;

namespace Sadk.Tests.Formats;

/// <summary>
/// The player colour table (players-victory.md §2) and the colour ramps (animation-models.md §3.15) take their values from
/// the game's files; where a file leaves a value out, only the executable's own value stands in, never an invented one.
/// </summary>
public sealed class SettlerColoursTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "sadk-colours-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }

    GameSettings Settings() => GameSettings.Load(_ => null, root);

    void Write(string relative, string text)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void PlayerColoursComeFromMenuCfgAndKeepTheImageValuesElsewhere()
    {
        Write("scripts/menu.cfg", "menu.setPlayerColor(0, 0.01, 0.1, 0.60)\nmenu.setPlayerColor(3, 0.75, 0.46, 0.05)\n");
        var log = new List<string>();
        var c = SettlerColours.PlayerColours(Settings(), log);
        Assert.Empty(log);
        Assert.Equal(new[] { 0.01f, 0.1f, 0.6f }, c[0]);
        Assert.Equal(new[] { 0.75f, 0.46f, 0.05f }, c[3]);
        // g_PlayerColors S 0087ead8 in the program image: entry 1 red, entry 7 grey
        Assert.Equal(new[] { 1f, 0f, 0f }, c[1]);
        Assert.Equal(new[] { 0.5f, 0.5f, 0.5f }, c[7]);
    }

    [Fact]
    public void AMissingMenuCfgIsReported()
    {
        var log = new List<string>();
        var c = SettlerColours.PlayerColours(Settings(), log);
        Assert.Single(log);
        Assert.Equal(new[] { 0f, 0f, 1f }, c[0]);
    }

    [Fact]
    public void ARampWithoutSixteenValuesAddsNoVariant()
    {
        Write("character/settler_config.xml", "<Characters/>");
        var values = string.Concat(Enumerable.Range(0, 16).Select(i => $"<C value=\"{i / 15f} 0 0\"/>"));
        Write("character/color_slots.xml",
            $"<Colors><ColorRamps><ColorRamp slot=\"Full\">{values}</ColorRamp><ColorRamp slot=\"Short\"><C value=\"1 1 1\"/><C/></ColorRamp></ColorRamps><ColorMaps/></Colors>");
        var c = SettlerColours.Load(Settings());
        var full = Assert.Single(c.RampGroups);
        Assert.Equal("Full", full.Name);
        Assert.Equal(0xff000000u, full.Variants.Single()[0]);
        Assert.Equal(0xffff0000u, full.Variants.Single()[15]);
        Assert.Contains(c.Log, l => l.Contains("Short"));
    }
}
