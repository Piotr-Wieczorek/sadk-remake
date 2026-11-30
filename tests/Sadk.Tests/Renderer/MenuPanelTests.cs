using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The game menu's panels and the sacrifice target chooser without a scene tree (sadk-resurrected docs/sim/ingame-ui.md
/// §3.8.8, §3.8.9; save-format.md §3.7): the chooser's players, the load panel's list, the combo box's fitted text and the
/// places the layouts give the requester, the load panel and the chooser. The layout and world cases need the converted
/// installation.
/// </summary>
public sealed class MenuPanelTests
{
    static readonly Vector2 Screen = new(1024, 768);

    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    [Fact]
    public void TheTargetChooserOffersTheActiveEnemiesStillPlaying()
    {
        if (!MatchKit.Available) return;
        var world = MatchKit.Build(MatchKit.Map("MP_2P_steinfjord"));
        var players = world.View<IPlayersView>()!;
        bool Used(int i) => i < world.Setup.Slots.Count && world.Setup.Slots[i].Kind != SlotKind.Closed;
        // ShowTargetChoice S 00627210: the other active player, not the local one
        Assert.Equal(new[] { 1 }, SacrificeTargetPanel.Eligible(players, world.View<IVictoryView>(), Used, false, 0));
        Assert.Equal(new[] { 0 }, SacrificeTargetPanel.Eligible(players, world.View<IVictoryView>(), Used, false, 1));
        // a slot that is not used offers nothing
        Assert.Empty(SacrificeTargetPanel.Eligible(players, world.View<IVictoryView>(), i => i == 0, false, 0));
    }

    [Theory]
    [InlineData("Alpha", 100, "Alpha")]
    [InlineData("Alphabet", 6, "Alp...")]
    [InlineData("Alphabet", 3, null)]
    public void TheChosenTextIsCutWithDotsUntilItFits(string text, int width, string? shown) =>
        // Text::SetTextFitted S 004b4e60 with one pixel per character
        Assert.Equal(shown, UiCombo.FitText(text, width, t => t.Length));

    [Fact]
    public void TheLoadPanelListsTheSavesByName()
    {
        var dir = Path.Combine(AppContext.BaseDirectory, "loadpanel-test");
        if (Directory.Exists(dir)) Directory.Delete(dir, true);
        Directory.CreateDirectory(dir);
        try
        {
            foreach (var n in new[] { "b.aav", "a.aav", "c.sav", "B2.aav" }) File.WriteAllText(Path.Combine(dir, n), "");
            // *.aav without the extension (S 0060da50); a .sav is not listed; NTFS's case-insensitive name order
            Assert.Equal(new[] { "a", "b", "B2" }, LoadSavePanel.List(dir));
            Assert.Empty(LoadSavePanel.List(Path.Combine(dir, "missing")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ThePanelsStandWhereTheirLayoutsPutThem()
    {
        var templates = Converted(UiLayout.TemplatesFile);
        var t = new UiTemplates(templates);
        if (Converted(Requester.LayoutFile) is { } requester)
        {
            var root = t.Element(requester.Root!);
            var frame = new Vector2(480, 224);
            Assert.Equal(frame, root.Child("dialog").Rect(Screen, Screen).Size);
            // yes / no: NormalDialog_BigButton (140 x 28) 80 left and right of the centre at y 162
            Assert.Equal(new Rect2(90, 162, 140, 28), root.Child("yes").Rect(frame, Screen));
            Assert.Equal(new Rect2(250, 162, 140, 28), root.Child("no").Rect(frame, Screen));
            Assert.Equal("12", root.Child("yes").Attr("type"));
            Assert.Equal(new Vector2(240, 106), root.Child("text").Rect(frame, Screen).Position);
            Assert.False(root.Child("autosave").Bool("visible", true));
        }
        if (Converted(LoadSavePanel.LayoutFile) is { } load)
        {
            var root = t.Element(load.Root!);
            Assert.Equal(new Rect2((1024 - 366) / 2f, (768 - 442) / 2f, 366, 442), root.Rect(Screen, Screen));
            var size = new Vector2(366, 442);
            Assert.Equal(new Rect2(38, 80, 281, 234), root.Child("listbox").Rect(size, Screen));
            Assert.Equal(new Vector2(281, 25), root.Child("closeButton").Rect(size, Screen).Position);
            Assert.Equal("!Load", root.Attr("textLoad"));
        }
        if (Converted(UiLayout.IngameFile) is { } game)
        {
            var chooser = t.Element(game.Root!).Child("sacrificetargetpanel");
            Assert.Equal(new Vector2(104, 100), chooser.Rect(Screen, Screen).Size);
            // the entry: 100 x 20, centred across the panel
            Assert.Equal(new Rect2(2, 0, 100, 20), chooser.Child("entry").Rect(new Vector2(104, 100), Screen));
            // the quest log's list slider (ChatScrollbar: aligny center from the template) and the description's
            var log = t.Element(game.Root!).Child("questlog");
            Assert.Equal(new Rect2(279, 14.5f + 3, 21, 74), log.Child("questlist").Child("slider").Rect(new Vector2(300, 103), Screen));
            Assert.Equal(new Rect2(319, 168 + 60, 21, 156), log.Child("descslider").Rect(new Vector2(370, 492), Screen));
            // the quest rows and the chooser's entries have no mapping of their own: nothing shows until hovered or marked
            // (S 004af080), not the opaque ui_menus 10 10 11 11 their shape names
            var row = UiButtonMappings.Of(log.Child("questitemtemplate"));
            Assert.Equal(new UiButtonMappings(UiButtonMappings.Zero, "32 784 16 26", UiButtonMappings.Zero, "353 937 382 26", true), row);
            var entry = UiButtonMappings.Of(chooser.Child("entry"));
            Assert.Equal((UiButtonMappings.Zero, "312 256 102 16"), (entry.Normal, entry.Hover));
            // the drop-downs' rows: 120 x 18 (the box is 124 wide; the rows stand at its x 0)
            Assert.Equal(new Vector2(120, 18), t.Element(game.Root!).Child("cbMenu").Child("item").Rect(Screen, Screen).Size);
        }
    }
}
