using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Formats.Settings;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The players' colours (<see cref="PlayerPalette"/>, renderer.md §7.3 "Player colours"): the original's eight from the
/// installation's tables, then core.game's four of <c>visuals/player-colours.xml</c>, so twelve players can each have their own;
/// the colour buttons cycle through all of them.
/// </summary>
public class PlayerPaletteTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static XDocument CoreGameDocument() =>
        XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.game", "assets", PlayerPalette.DocumentPath));

    // the original's tables as the shipped menu.cfg and iconconfig.xml set them (the program image's where no file is read)
    static Color[] World() => SettlerColours.PlayerColours((string?)null).Select(c => new Color(c[0], c[1], c[2])).ToArray();

    /// <summary>
    /// core.game's palette: the original's eight unchanged, then yellow, pink, light green and brown, each with its interface
    /// colour, all twelve told apart.
    /// </summary>
    [Fact]
    public void CoreGameGivesTwelveColours()
    {
        var world = World();
        var ui = UiPlayerColours.ImageDefaults;
        var p = PlayerPalette.Build(world, ui, CoreGameDocument());
        Assert.Empty(p.Problems);
        Assert.Equal(12, p.Count);
        Assert.Equal(12, p.Interface.Count);
        for (int i = 0; i < PlayerPalette.OriginalCount; i++)
        {
            Assert.Equal(world[i], p.Of(i));
            Assert.Equal(ui[i], p.InterfaceOf(i));
        }
        Assert.Equal(new Color(0.85f, 0.75f, 0.10f), p.Of(8));
        Assert.Equal(new Color(1f, 1f, 0.45f), p.InterfaceOf(8));
        // every two colours differ clearly in the world and in the interface
        static float Apart(Color a, Color b) => MathF.Abs(a.R - b.R) + MathF.Abs(a.G - b.G) + MathF.Abs(a.B - b.B);
        for (int i = 0; i < p.Count; i++)
            for (int j = i + 1; j < p.Count; j++)
            {
                Assert.True(Apart(p.Of(i), p.Of(j)) > 0.25f, $"world {i} and {j}");
                Assert.True(Apart(p.InterfaceOf(i), p.InterfaceOf(j)) > 0.25f, $"interface {i} and {j}");
            }
        Assert.Equal(Colors.White, p.Of(12));
        Assert.Equal(Colors.White, p.InterfaceOf(-1));
    }

    /// <summary>
    /// A mod's entries: an index below eight replaces the original's colour, the interface colour defaults to the world's, an
    /// index no one gives is white and reported, an entry without a usable id or world colour is reported and left out.
    /// </summary>
    [Fact]
    public void EntriesReplaceAddAndReport()
    {
        var doc = XDocument.Parse("""
            <PlayerColours>
              <Colour id="2" world="#336699"/>
              <Colour id="9" world="0.1 0.2 0.3" interface="255 0 0"/>
              <Colour id="x" world="1 1 1"/>
              <Colour id="10"/>
            </PlayerColours>
            """);
        var p = PlayerPalette.Build(World(), UiPlayerColours.ImageDefaults, doc);
        Assert.Equal(10, p.Count);
        Assert.Equal(new Color(0x33 / 255f, 0x66 / 255f, 0x99 / 255f), p.Of(2));
        Assert.Equal(p.Of(2), p.InterfaceOf(2));
        Assert.Equal(new Color(0.1f, 0.2f, 0.3f), p.Of(9));
        Assert.Equal(new Color(1f, 0f, 0f), p.InterfaceOf(9));
        Assert.Equal(Colors.White, p.Of(8));
        Assert.Equal(3, p.Problems.Count);
        Assert.Contains(p.Problems, s => s.Contains("index 8"));
        Assert.Contains(p.Problems, s => s.Contains("\"x\""));
        Assert.Contains(p.Problems, s => s.Contains("\"10\"") && s.Contains("no world colour"));
    }

    /// <summary>
    /// The free game's colour button runs through the whole palette and round to the first (the original's <c>mod 8</c>,
    /// S 005e8050, through the palette's count).
    /// </summary>
    [Fact]
    public void TheFreeGameCyclesThroughThePalette()
    {
        var setup = new FreeGameSetup(MatchKit.Registry) { Colours = 12 };
        int start = setup.Slots()[1].Colour;
        var seen = new HashSet<int> { start };
        for (int i = 0; i < 11; i++)
        {
            setup.CycleColour(1);
            Assert.True(seen.Add(setup.Slots()[1].Colour));
        }
        Assert.Equal(Enumerable.Range(0, 12), seen.Order());
        setup.CycleColour(1);
        Assert.Equal(start, setup.Slots()[1].Colour);
        Assert.Equal(PlayerPalette.OriginalCount, new FreeGameSetup(MatchKit.Registry).Colours);
    }
}
