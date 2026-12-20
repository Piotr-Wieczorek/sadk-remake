using System.Xml.Linq;
using Core.Game;
using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Core.Game.ReadModel.Queries;
using Godot;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Settings;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The settings panel's widgets and rules and the pause panel without a scene tree (sadk-resurrected docs/sim/ui-toolkit.md
/// §3.8, ingame-ui.md §3.4, §3.8.2): <c>Slider2</c>'s track, snap and value text, the diplomacy rows' rules, the UI's player
/// colours from <c>iconconfig.xml</c>, the pause band's size and the pause text's pulse.
/// </summary>
public sealed class SettingsPanelTests
{
    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    // ── Slider2 ───────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void TemplateSlidersThrottleRunsFrom16To105()
    {
        // templates.xml <slider>: 130 × 18, leftUp 17 wide at x 0 offset −1, rightDown 17 wide right-aligned offset 2, a
        // throttle 10 wide: GetTrackStart S 004cf720 = −1 + 17, GetTrackEnd S 004cf820 = 130 − 17 + 2 − 10
        var templates = Converted(UiLayout.TemplatesFile);
        if (templates is null) return;
        var t = new UiTemplates(templates);
        var slider = t.Element(XDocument.Parse("<root><s template=\"slider\"/></root>").Root!.Element("s")!);
        var screen = new Vector2(1024, 768);
        var size = slider.Rect(screen, screen).Size;
        Assert.Equal(new Vector2(130, 18), size);
        var left = slider.Child("leftUp").Rect(size, screen);
        var right = slider.Child("rightDown").Rect(size, screen);
        var throttle = slider.Child("throttle").Rect(size, screen);
        Assert.Equal((16f, 105f), UiSlider.Track(left, right, size.X, throttle.Size.X));
        // without visible arrows the track is the whole width less the throttle
        Assert.Equal((0f, 120f), UiSlider.Track(null, null, size.X, throttle.Size.X));
    }

    [Theory]
    [InlineData(0.34f, 10, 3f / 9f)]     // floor(0.34 · 9 + 0.5) = 3
    [InlineData(0.05f, 10, 0f)]          // floor(0.95) = 0
    [InlineData(0.06f, 10, 1f / 9f)]     // floor(1.04) = 1
    [InlineData(0.37f, 0, 0.37f)]        // no snapping
    [InlineData(0.37f, 1, 0.37f)]        // one position does not snap either
    [InlineData(1.2f, 0, 1f)]            // clamped
    [InlineData(-0.1f, 10, 0f)]
    public void SetValueSnapsThenClamps(float v, int snapCount, float expected) =>
        Assert.Equal(expected, UiSlider.Snap(v, snapCount), 6);

    [Theory]
    [InlineData("%.0f%%", 37.6, "38%")]  // the shipped format
    [InlineData("%.1f", 2.04, "2.0")]
    [InlineData("%f", 1.5, "1.500000")]  // the default precision 6
    [InlineData("%.f", 7.7, "8")]        // an empty precision is 0
    [InlineData("100%%", 0.0, "100%")]
    [InlineData("%d", 3.0, "%d")]        // another conversion stays as written
    public void ValueTextFormatsLikePrintf(string format, double v, string expected) =>
        Assert.Equal(expected, UiSlider.Printf(format, v));

    // ── the diplomacy rows ────────────────────────────────────────────────────────────────────────────────────────

    sealed record FakePlayer(int Index, bool Active = true, string Name = "", bool NameIsKey = false, SlotKind Kind = SlotKind.Computer,
        int ColorIndex = 0, int Team = -1, int[]? Spotted = null, int[]? Enemies = null) : IPlayerView
    {
        public RegistryEntry? Tribe => null;
        public int State => 0;
        public bool MinesNeedFood => false;
        public bool HasSpotted(int other) => Spotted?.Contains(other) ?? false;
        public bool HasReached(int other) => false;
        // players.hostility's answer: the listed slots, else the original's team formula is not this fake's to know
        public bool IsEnemyOf(int other) => Enemies?.Contains(other) ?? other != Index;
        public IMilitarySettingsView Military => throw new NotSupportedException();
    }

    [Fact]
    public void ARowShowsAnActiveNamedSpottedPlayer()
    {
        var local = new FakePlayer(0, Kind: SlotKind.LocalHuman, Spotted: new[] { 0, 1 });
        Assert.True(DiplomacyRules.Shows(new FakePlayer(1, Name: "a"), local, 0));
        Assert.True(DiplomacyRules.Shows(local, local, 0));
        Assert.False(DiplomacyRules.Shows(new FakePlayer(2, Name: "a"), local, 0));                    // not spotted
        Assert.False(DiplomacyRules.Shows(new FakePlayer(1, Active: false, Name: "a"), local, 0));     // inactive
        Assert.False(DiplomacyRules.Shows(new FakePlayer(1, Name: "a", Kind: SlotKind.Closed), local, 0));
        // IsShownInPlayerLists S 005be7a0: a nameless player is hidden only on a map of type 1
        Assert.False(DiplomacyRules.Shows(new FakePlayer(1), local, 1));
        Assert.True(DiplomacyRules.Shows(new FakePlayer(1), local, 0));
    }

    /// <summary>
    /// A loaded campaign lists its players as the campaign did: the lists, names and avatars ask the map info's type
    /// (<c>MapInfo+0x1d0</c>, which the save keeps), not the loaded setup's 110. Before, a loaded C01 showed the nameless
    /// Olympus player, "!Player" for Garibald and the Bavarian tribe avatar in his row (the maintainer's C01 play-test,
    /// 2026-11-27).
    /// </summary>
    [Fact]
    public void ALoadedCampaignKeepsItsPlayerListsNamesAndAvatars()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("C01");
        var world = MatchKit.BuildScripted(map);
        var save = SaveGame.Parse(MatchKit.Host(world).Save(), MatchKit.Registry);
        var loaded = World.Load(MatchKit.Catalog(), MatchKit.Registry, save, map.ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport));
        Assert.Equal(MapTypes.Save, loaded.Setup.MapType);
        foreach (var w in new[] { world, loaded })
        {
            Assert.Equal(1, DiplomacyRules.MapType(w));
            var table = w.View<IPlayersView>()!;
            var garibald = table.PlayerOf(0);
            Assert.Equal((garibald.Name, true), DiplomacyRules.DisplayName(garibald, 0, DiplomacyRules.MapType(w), false));
            Assert.Equal(garibald.Name, Core.Game.Rendering.Avatars.AvatarNames.ForPlayer(w, 0, garibald, out _));
            // the temple's player (slot 3) has no name: no row
            Assert.Equal("", table.PlayerOf(3).Name);
            Assert.False(DiplomacyRules.IsShownInPlayerLists(table.PlayerOf(3), DiplomacyRules.MapType(w)));
        }
    }

    [Fact]
    public void ARowsRelationIsThePlayersOwnAnswer()
    {
        // players.hostility answers through the player (IPlayerView.IsEnemyOf, PlayerRow.IsEnemyOf): the rows do not compute the
        // team formula themselves, so a mod's relation shows; the viewer's own row is friendly whatever the answer
        var local = new FakePlayer(0, Team: 1, Enemies: new[] { 0 });
        Assert.False(DiplomacyRules.IsEnemy(local, local));
        Assert.False(DiplomacyRules.IsEnemy(new FakePlayer(1, Team: 2, Enemies: Array.Empty<int>()), local));
        Assert.True(DiplomacyRules.IsEnemy(new FakePlayer(1, Team: 1, Enemies: new[] { 0 }), local));
        var row = PlayerRow.None(1) with { Active = true, Team = 2, Enemies = 0 };
        var me = PlayerRow.None(0) with { Active = true, Team = 1, Enemies = 1u << 1 };
        Assert.False(DiplomacyRules.IsEnemy(row, me));
        Assert.True(DiplomacyRules.IsEnemy(row with { Enemies = 1u }, me));
        Assert.False(DiplomacyRules.IsEnemy(me with { Enemies = 1u }, me));
    }

    [Fact]
    public void TheBaseGamesRowsKeepTheTeamFormula()
    {
        // the base game's answer is the original's formula (S 005be280): another team or no team, never the player itself
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_6P_ship_ahoi");
        int[] teams = [1, 1, 2, -1];
        var world = MatchKit.Build(map, MatchKit.WithoutComputers(map) is var s
            ? s with { Slots = [.. s.Slots.Select((slot, i) => i < teams.Length ? slot with { Team = teams[i] } : slot)] } : null);
        var players = world.View<IPlayersView>()!;
        var rows = Enumerable.Range(0, 4).Select(i => PlayerRow.Of(players.PlayerOf(i), null, 8)).ToArray();
        for (int i = 0; i < 4; i++)
        for (int j = 0; j < 4; j++)
        {
            bool formula = i != j && (rows[i].Team != rows[j].Team || rows[i].Team == -1);
            Assert.Equal(formula, DiplomacyRules.IsEnemy(rows[i], rows[j]));
            Assert.Equal(formula, DiplomacyRules.IsEnemy(players.PlayerOf(i), players.PlayerOf(j)));
        }
    }

    [Fact]
    public void DisplayNamesFollowPlayerGetDisplayName()
    {
        var computer = new FakePlayer(1, Name: "!Scots_AI_2_1", NameIsKey: true);
        var human = new FakePlayer(2, Name: "Alice");
        // map types 1 and 0x65: the name is a text key
        Assert.Equal(("Alice", true), DiplomacyRules.DisplayName(human, 0, 1, false));
        Assert.Equal(("Alice", true), DiplomacyRules.DisplayName(human, 0, 0x65, false));
        // offline, the viewer's own row: the profile name's last fallback
        Assert.Equal((DiplomacyRules.LocalProfileFallback, true), DiplomacyRules.DisplayName(human, 2, 0, false));
        // a network match: the own name as it is
        Assert.Equal(("Alice", false), DiplomacyRules.DisplayName(human, 2, 0, true));
        Assert.Equal(("!Scots_AI_2_1", true), DiplomacyRules.DisplayName(computer, 0, 0, false));
        Assert.Equal(Color.Color8(0, 255, 138), DiplomacyRules.FriendlyColour);
        Assert.Equal(Color.Color8(255, 144, 0), DiplomacyRules.EnemyColour);
    }

    // ── the UI's player colours ───────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("1 0.9 0 1", 1f, 0.9f, 0f, 1f)]
    [InlineData("0 0 1", 0f, 0f, 1f, 1f)]                     // three numbers: alpha 1
    [InlineData("255 128 0 255", 1f, 128f / 255f, 0f, 1f)]    // above 1: bytes
    [InlineData("0.5 255 0 0.25", 0.5f, 1f, 0f, 0.25f)]       // each number on its own
    [InlineData("#FF8000", 1f, 128f / 255f, 0f, 1f)]
    [InlineData("#FF800040", 1f, 128f / 255f, 0f, 64f / 255f)]
    public void ColoursParseLikeReadColorAttr(string text, float r, float g, float b, float a)
    {
        var c = UiPlayerColours.ParseColour(text);
        Assert.NotNull(c);
        Assert.Equal(r, c!.Value.R, 5);
        Assert.Equal(g, c.Value.G, 5);
        Assert.Equal(b, c.Value.B, 5);
        Assert.Equal(a, c.Value.A, 5);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("1 2")]
    [InlineData("a b c")]
    [InlineData("#FF80")]
    public void UnreadableColoursAreNull(string? text) => Assert.Null(UiPlayerColours.ParseColour(text));

    [Fact]
    public void PlayerColoursComeFromIconconfig()
    {
        var doc = Converted(UiLayout.IconConfigFile);
        if (doc is null) return;
        var e = doc.Root!.Element("PlayerColors")!;
        var table = UiPlayerColours.Read(doc);
        Assert.Equal(8, table.Length);
        for (int i = 0; i < UiPlayerColours.Attributes.Count; i++)
            Assert.Equal(UiPlayerColours.ParseColour((string?)e.Attribute(UiPlayerColours.Attributes[i])), table[i]);
        // without the document: the program image's table
        Assert.Equal(UiPlayerColours.ImageDefaults, UiPlayerColours.Read(null));
        Assert.Equal(UiPlayerColours.ImageDefaults, UiPlayerColours.Read(XDocument.Parse("<IconConfig/>")));
    }

    // ── the pause panel ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void PauseBandTakesTheScreenWidthOrTheLayoutsSize()
    {
        var doc = Converted(PausePanelOverlay.LayoutFile);
        if (doc is null) return;
        var layout = PausePanelLayout.Read(doc)!;
        Assert.Equal(new[] { "2048", "43" }, layout.BarSize);
        var screen = new Vector2(2560, 1440);
        Assert.Equal(new Vector2(2560, 43), PausePanelView.BarSize(layout.BarSize, screen, PauseBar.FullWidth));
        Assert.Equal(new Vector2(2048, 43), PausePanelView.BarSize(layout.BarSize, screen, PauseBar.Original));
        Assert.Equal(PauseBar.FullWidth, CoreGameSettings.PauseBand);
    }

    [Theory]
    [InlineData(0f, 0.85f)]
    [InlineData(0.25f, 1f)]
    [InlineData(0.5f, 0.85f)]
    [InlineData(0.75f, 0.7f)]
    public void PauseTextPulsesBetween07And1(float phase, float alpha) =>
        Assert.Equal(alpha, PausePanelView.PulseAlpha(phase), 5);
}
