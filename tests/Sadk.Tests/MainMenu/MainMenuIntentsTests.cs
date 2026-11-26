using System.Runtime.CompilerServices;
using System.Xml.Linq;
using Core.Game.Rendering;
using Core.MainMenu;
using Sadk.Engine.Intents;
using Xunit;

namespace Sadk.Tests.MainMenu;

/// <summary>
/// The main menu as data (docs/remake/mods.md §11a.4): the panels and entries that core.mainmenu's and core.game's
/// <c>intents.xml</c> declare are the original's menu (<c>menumain.xml</c>, <c>HandleButtonClicks</c> S 005e27c0,
/// <c>SwitchPanel</c> S 005df8b0, <c>GoBackPanel</c> S 005dfc00), and a mod's entry finds its place among them.
/// </summary>
public sealed class MainMenuIntentsTests
{
    static string Repo([CallerFilePath] string here = "") => Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    static readonly string[] IntentFiles = { "src/Base/core.mainmenu/intents.xml", "src/Base/core.game/intents.xml" };

    // the listeners of the built-in mods that emit key on engine.start, in load order (core.mainmenu, then core.game), as the
    // records their handler gets; a later file's remove="true" takes an earlier listener of the id away, as the intent table does
    static List<T> Declared<T>(string key) where T : class
    {
        var listeners = new List<XElement>();
        foreach (var file in IntentFiles)
            foreach (var on in XDocument.Load(Path.Combine(Repo(), file)).Descendants("On"))
            {
                if ((bool?)on.Attribute("remove") == true) listeners.RemoveAll(l => (string?)l.Attribute("id") == (string?)on.Attribute("id"));
                else listeners.Add(on);
            }
        var list = new List<T>();
        foreach (var on in listeners)
        {
            if ((string?)on.Attribute("event") != "engine.start" || (string?)on.Attribute("emit") != key) continue;
            var values = on.Elements("Set").ToDictionary(s => (string)s.Attribute("name")!, s => (object)(string)s.Attribute("value")!,
                StringComparer.OrdinalIgnoreCase);
            list.Add(IntentParams.Create<T>(new Intent(key, values)));
        }
        return list;
    }

    static List<MenuItem> Entries() => Declared<MenuItem>("core.mainmenu.addmenuitem");

    static List<MenuPanel> Panels() => Declared<MenuPanel>("core.mainmenu.addmenupanel");

    // what the entry's click emits, in the form an entry writes it; null for none
    static string? Emits(MenuItem item) => item.Intent is null ? null : item.Params is { Length: > 0 } p ? $"{item.Emit}?{p}" : item.Emit;

    [Fact]
    public void ThePanelsAreTheOriginalsWithTheirCameraPresetsAndWaysBack()
    {
        var panels = Panels().ToDictionary(p => p.Id);
        // SwitchPanel S 005df8b0: preset 0 on panel 0, 1 on panel 1, none on the campaign panel
        Assert.Equal((0, MainMenuRules.PanelMain, true), (panels["PanelMain"].Preset, panels["PanelMain"].Back, panels["PanelMain"].Rows));
        Assert.Equal((1, MainMenuRules.PanelMain, true), (panels["PanelSinglePlayer"].Preset, panels["PanelSinglePlayer"].Back, panels["PanelSinglePlayer"].Rows));
        // GoBackPanel S 005dfc00: from the campaign panel to the single-player panel; its buttons stand where the layout has them
        Assert.Equal((-1, MainMenuRules.PanelSinglePlayer, false), (panels["PanelCampaign"].Preset, panels["PanelCampaign"].Back, panels["PanelCampaign"].Rows));
        // the remake's own panel: back to the main panel, the camera stays
        Assert.Equal((-1, MainMenuRules.PanelMain, true), (panels["core.mainmenu.extras"].Preset, panels["core.mainmenu.extras"].Back, panels["core.mainmenu.extras"].Rows));
        // core.game's network games: the single-player panel's camera preset, back to the main panel
        Assert.Equal((1, MainMenuRules.PanelMain, true), (panels["core.game.multiplayer"].Preset, panels["core.game.multiplayer"].Back, panels["core.game.multiplayer"].Rows));
        Assert.All(panels.Values, p => Assert.Equal("LogoSettlers", p.Limit));
    }

    [Fact]
    public void TheEntriesAreTheOriginalsButtonsWithTheOriginalsActions()
    {
        var added = Entries();
        IEnumerable<(string, string?)> On(string panel) => MainMenuRules.PanelEntries(added, panel).Select(i => (i.Button ?? i.Id, Emits(i)));
        // HandleButtonClicks S 005e27c0 keys 0..4, the remake's "Mods & tools" above "Exit"; key 1's row is core.game's
        // Multiplayer (the layout's BtMultiplayer), which takes core.mainmenu's lobby entry away
        Assert.Equal(new (string, string?)[]
        {
            ("BtSinglePlayer", "core.mainmenu.panel?id=PanelSinglePlayer"), ("BtMultiplayer", "core.mainmenu.panel?id=core.game.multiplayer"),
            ("BtSettings", "engine.options"),
            ("BtCredits", "core.mainmenu.credits"), ("core.mainmenu.extras", "core.mainmenu.panel?id=core.mainmenu.extras"),
            ("BtExitGame", "core.mainmenu.exit"),
        }, On("PanelMain"));
        // keys 5..9: free game and load game are core.game's
        Assert.Equal(new (string, string?)[]
        {
            ("BtCampaign", "core.mainmenu.panel?id=PanelCampaign"), ("BtFreegame", "core.game.freegame"), ("BtLoad", "core.game.loadgame"),
            ("BtContinue", "core.mainmenu.continue"), ("BtBack", "core.mainmenu.back"),
        }, On("PanelSinglePlayer"));
        // key 10; CampaignBack1 is not registered by the original either
        Assert.Equal(new (string, string?)[] { ("CampaignBack0", "core.mainmenu.back") }, On("PanelCampaign"));
        Assert.DoesNotContain(added, i => i.Button is "CampaignBack1");
        // core.game's network games: the online lobby (the layout's BtLobby), the LAN's games, the way back with Esc
        Assert.Equal(new (string, string?)[]
        {
            ("BtLobby", "core.game.lobby"), ("core.game.lan", "core.game.lan"), ("core.game.multiplayerback", "core.mainmenu.back"),
        }, On("core.game.multiplayer"));
        var network = MainMenuRules.PanelEntries(added, "core.game.multiplayer");
        Assert.Equal(("n", "27"), (network[1].Hotkey, network[2].Hotkey));
        // BtContinue is enabled only with a last save (S 005e1dfd)
        Assert.Equal(MainMenuConditions.LastSave, added.Single(i => i.Button == "BtContinue").Enabled);
        // the remake's panel: the mods screen, then the tools' entries, then the way back with Esc
        var extras = MainMenuRules.PanelEntries(added, "core.mainmenu.extras");
        Assert.Equal(new[] { "core.mainmenu.mods", "core.mainmenu.extrasback" }, extras.Select(i => i.Id));
        Assert.Equal(("engine.mods", "core.mainmenu.back", "27"), (Emits(extras[0]), Emits(extras[1]), extras[1].Hotkey));
    }

    [Fact]
    public void TheEntriesTakeTheLayoutsRows()
    {
        if (TestPaths.Conversion() is not { } conversion) return;
        var banner = XDocument.Load(Path.Combine(conversion, "data", MainMenuView.LayoutFile)).Root!.Element("Banner")!;
        static float RowOf(XElement e) => float.Parse(((string)e.Element("deployment")!.Attribute("pos")!).Split(' ')[1], System.Globalization.CultureInfo.InvariantCulture);
        var added = Entries();
        foreach (var panel in new[] { "PanelMain", "PanelSinglePlayer" })
        {
            var layout = banner.Element(panel)!.Elements().Where(e => (string?)e.Attribute("controltype") == "MainMenuButton").ToList();
            var (first, spacing) = MainMenuRules.RowGeometry(layout.Select(RowOf))!.Value;
            Assert.Equal((50f, 80f), (first, spacing));
            var entries = MainMenuRules.PanelEntries(added, panel);
            var rows = MainMenuRules.Rows(entries.Count, first, spacing, 10_000f);
            var rowOf = entries.Select((e, i) => (e.Button, Row: i < rows.Entries.Length ? rows.Entries[i] : rows.Last)).ToList();
            // every button of the original's stands in its layout row; on the main panel "Exit" moves one row lower for
            // "Mods & tools", which takes Exit's row
            foreach (var (button, row) in rowOf.Where(r => r.Button is not null))
            {
                float expected = RowOf(layout.Single(e => e.Name.LocalName == button));
                Assert.Equal(button == "BtExitGame" ? expected + spacing : expected, row);
            }
        }
    }

    [Fact]
    public void CoreGamesPatchShowsTheLayoutsMultiplayerButton()
    {
        // the install's BtMultiplayer is hidden; core.game's patch shows it, so its entry takes the layout's caption and hotkey
        if (TestPaths.Conversion() is not { } conversion) return;
        using var vfs = new Sadk.Engine.Assets.VirtualFileSystem();
        vfs.Mount(new Sadk.Engine.Assets.DirectoryLayer("install", Path.Combine(conversion, "data")));
        var mod = new Sadk.Engine.Assets.DirectoryLayer("mod:core.game", Path.Combine(Repo(), "src", "Base", "core.game"));
        var docs = new Sadk.Engine.Mods.PresentationDocuments(vfs, new[] { ("core.game", (Sadk.Engine.Assets.VfsLayer)mod) }, _ => { });
        var button = docs.Get(MainMenuView.LayoutFile)!.Root!.Element("Banner")!.Element(MainMenuRules.PanelMain)!.Element("BtMultiplayer")!;
        Assert.False(docs.Problems.HasErrors, string.Join("\n", docs.Problems.Select(p => p.Message)));
        Assert.Null(button.Attribute("visible"));
        Assert.Equal(("!MULTIPLAYER", "m"), ((string?)button.Element("text")!.Attribute("content"), (string?)button.Attribute("hotkey")));
    }

    [Fact]
    public void AModsEntryWithoutPanelOrOrderStandsOnTheMainPanelAboveExit()
    {
        var added = Entries();
        added.Add(new MenuItem("vikings.overview", "Vikings", "vikings.overview"));
        var main = MainMenuRules.PanelEntries(added, MainMenuRules.PanelMain).Select(i => i.Id).ToList();
        Assert.Equal(new[] { "core.mainmenu.extras", "vikings.overview", "core.mainmenu.quit" }, main.TakeLast(3));
        // an order places it among the original's buttons
        added.Add(new MenuItem("vikings.saga", "Saga", "vikings.saga", Order: 150));
        Assert.Equal(new[] { "core.mainmenu.singleplayer", "vikings.saga", "core.game.multiplayer" },
            MainMenuRules.PanelEntries(added, MainMenuRules.PanelMain).Take(3).Select(i => i.Id));
    }

    [Fact]
    public void AnEntryNamingALayoutButtonTakesItOverAndOneOfTheSameIdReplacesIt()
    {
        var added = Entries();
        added.Add(new MenuItem("vikings.freegame", Emit: "vikings.setup", Panel: "PanelSinglePlayer", Button: "BtFreegame", Order: 200));
        var sp = MainMenuRules.PanelEntries(added, "PanelSinglePlayer");
        Assert.Equal("vikings.setup", Emits(sp.Single(i => i.Button == "BtFreegame")));
        Assert.DoesNotContain(sp, i => i.Id == "core.game.freegame");
        // the same button on another panel is another button
        added.Add(new MenuItem("vikings.load", Emit: "vikings.load", Button: "BtLoad"));
        Assert.Contains(MainMenuRules.PanelEntries(added, "PanelSinglePlayer"), i => i.Id == "core.game.loadgame");
        Assert.Contains(MainMenuRules.PanelEntries(added, "PanelMain"), i => i.Id == "vikings.load");
    }

    [Fact]
    public void AMissionTileStartsTheMatchThroughCoreGamesListener()
    {
        // the tile announces the event; core.game's listener turns it into core.game.match
        var ev = typeof(CampaignMapChosen).GetCustomAttributes(typeof(EventAttribute), false).OfType<EventAttribute>().Single();
        var on = XDocument.Load(Path.Combine(Repo(), "src/Base/core.game/intents.xml")).Descendants("On").Single(o => (string?)o.Attribute("event") == ev.Id);
        Assert.Equal("core.game.match", (string?)on.Attribute("emit"));
        // the listener passes the event's parameters that the target declares (IntentBus.Produce), plus its constants
        var target = IntentParams.Declare(typeof(MatchParams)).Select(p => p.Name).ToHashSet();
        var tile = IntentParams.From(new CampaignMapChosen("C03", 1, "Main", 2));
        var produced = tile.Where(p => target.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        foreach (var set in on.Elements("Set")) produced[(string)set.Attribute("name")!] = (string)set.Attribute("value")!;
        // StartCampaignMap S 005df2c0: the map's file, the difficulty as the start resources, the loading screen, the menu back
        var match = IntentParams.Create<MatchParams>(new Intent("core.game.match", produced));
        Assert.Equal(("C03", 1, true, "core.mainmenu.main"), (match.Map, match.Resources, match.Loading, match.Back));
        // a campaign map ignores the free game's slots
        Assert.Null(match.Slots);
        Assert.Equal(new[] { "back", "loading", "map", "resources" }, produced.Keys.Order());
    }

    [Theory]
    [InlineData(null, "PanelMain")]
    [InlineData("0", "PanelMain")]
    [InlineData("1", "PanelSinglePlayer")]
    [InlineData("2", "PanelCampaign")]
    [InlineData("vikings.panel", "vikings.panel")]
    public void TheMenuOpensOnAPanelByItsIdOrTheOriginalsNumber(string? given, string expected) =>
        Assert.Equal(expected, MainMenuRules.PanelId(given));
}
