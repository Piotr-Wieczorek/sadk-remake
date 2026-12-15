using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.Camera;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Options;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The options panel's rules against the original's numbers (frontend-screens.md §3.7; <c>nMenu::OptionsPanel</c>
/// S 005e5bd0, S 005e55b0, S 005e5560, S 005e54d0, S 005e64b0), its layout grid (<c>menuoptions.xml</c>), the original's match
/// camera (<c>nGame::Camera</c>, camera-input-cutscenes.md §3.1 to §3.5) and the autosave (S 0078b040).
/// </summary>
public sealed class OptionsPanelTests
{
    static XDocument? Converted(string path) =>
        MatchKit.Conversion is { } c && File.Exists(Path.Combine(c, "data", path)) ? XDocument.Load(Path.Combine(c, "data", path)) : null;

    static OptionTargets Targets(bool lobby = false)
    {
        var user = new ModSettings();
        CoreGameSettings.DeclareAll(user);
        return new OptionTargets
        {
            Render = new RenderSettings(), Window = new WindowSettings(), Audio = new AudioSettings(), Network = new NetworkSettings(),
            Interface = new InterfaceSettings(), Update = new UpdateSettings(), User = user, LobbyExists = lobby, DisplaySize = (1600, 900),
        };
    }

    // ── the name table and the combo boxes' mapping ──

    [Fact]
    public void TheNameTableHasTheOriginals27ControlsInItsOrder()
    {
        // g_OptionKeyNames S 0087ef48, filled by S 007c7570
        Assert.Equal(27, OriginalOptions.Names.Count);
        Assert.Equal("cVideoMode", OriginalOptions.Names[0]);
        Assert.Equal("cTextureQuality", OriginalOptions.Names[9]);
        Assert.Equal("cLobbyInvertMouse", OriginalOptions.Names[15]);
        Assert.Equal("masterVol", OriginalOptions.Names[16]);
        Assert.Equal("sScrollSpeed", OriginalOptions.Names[20]);
        Assert.Equal("cFreeCamera", OriginalOptions.Names[23]);
        Assert.Equal("cConnectionType", OriginalOptions.Names[26]);
        Assert.Equal(Enumerable.Range(16, 5), Enumerable.Range(0, 27).Where(OriginalOptions.IsSlider));
    }

    [Fact]
    public void EveryNameIsAControlOfTheLayout()
    {
        var doc = Converted(OptionsPanel.LayoutFile);
        if (doc is null) return;
        var names = doc.Descendants().Select(e => e.Name.LocalName).ToHashSet();
        Assert.All(OriginalOptions.Names, n => Assert.Contains(n, names));
        Assert.Equal("1024", (string?)doc.Root!.Attribute("minResolutionX"));
        Assert.Equal("720", (string?)doc.Root!.Attribute("minResolutionY"));
    }

    [Fact]
    public void ComboFractionIsTheIndexOverTheCountLessOne()
    {
        // S 005e5560
        Assert.Equal(0f, OriginalOptions.ComboFraction(0, 3));
        Assert.Equal(0.5f, OriginalOptions.ComboFraction(1, 3));
        Assert.Equal(1f, OriginalOptions.ComboFraction(2, 3));
        Assert.Equal(1f / 3f, OriginalOptions.ComboFraction(1, 4));
        Assert.Equal(1f, OriginalOptions.ComboFraction(1, 2));
    }

    [Theory]
    // S 005e54d0: trunc((f + 0.5 / (k − 1)) · (k − 1)), limited unsigned to k − 1
    [InlineData(0f, 3, 0)]
    [InlineData(0.24f, 3, 0)]
    [InlineData(0.25f, 3, 1)]
    [InlineData(1f / 3f, 3, 1)]
    [InlineData(0.5f, 3, 1)]
    [InlineData(2f / 3f, 3, 1)]
    [InlineData(0.75f, 3, 2)]
    [InlineData(1f, 3, 2)]
    [InlineData(1.25f, 3, 2)]
    [InlineData(-1f, 3, 2)]
    [InlineData(-0.2f, 3, 0)]
    [InlineData(0.5f, 2, 1)]
    [InlineData(0.4f, 2, 0)]
    public void ComboIndexRoundsAndLimitsAsTheOriginal(float fraction, int count, int index) =>
        Assert.Equal(index, OriginalOptions.ComboIndex(fraction, count));

    [Fact]
    public void ThePresetValuesShowOnTheNearestEntry()
    {
        // the quality presets' values (app-shell.md §3.10) on a Low / Medium / High combo box
        Assert.Equal(new[] { 0, 1, 1, 1, 2 }, new[] { 0f, 0.25f, 0.5f, 2f / 3f, 1f }.Select(v => OriginalOptions.ComboIndex(v, 3)));
        Assert.Equal(new[] { 0, 0, 1, 2 }, new[] { 0f, 1f / 6f, 1f / 3f, 1f }.Select(v => OriginalOptions.ComboIndex(v, 3)));
    }

    [Fact]
    public void MirrorQualityStoresAThreeQuarterRangeAboveAQuarter()
    {
        // S 005e5bd0 case 6, S 005e55b0 case 6
        Assert.Equal(new[] { 0.25f, 0.625f, 1f }, new[] { 0f, 0.5f, 1f }.Select(OriginalOptions.MirrorQualityOf));
        Assert.Equal(new[] { 0, 1, 2 }, new[] { 0.25f, 0.625f, 1f }.Select(q => OriginalOptions.ComboIndex(OriginalOptions.MirrorQualityFraction(q), 3)));
        // a quality of 0 shows below the first entry: −1/3 chops to 0
        Assert.Equal(0, OriginalOptions.ComboIndex(OriginalOptions.MirrorQualityFraction(0f), 3));
    }

    [Fact]
    public void TheScenesLevelsFollowTheOriginalsConversions()
    {
        // S 0067f6b0: trunc(v · 6 + 0.5) and trunc(v · 4 + 0.5); S 00769600: 128 << trunc(q · 4), none at 0
        Assert.Equal(new[] { 0, 3, 6 }, new[] { 0f, 0.5f, 1f }.Select(OriginalOptions.ShadowLevelOf));
        Assert.Equal(new[] { 0, 2, 4 }, new[] { 0f, 0.5f, 1f }.Select(OriginalOptions.ReflectionDetailOf));
        Assert.Equal(new[] { 0, 256, 512, 2048 }, new[] { 0f, 0.25f, 0.5f, 1f }.Select(OriginalOptions.ShadowMapOf));
        Assert.Equal(new[] { 256, 512, 2048 }, new[] { 0.25f, 0.625f, 1f }.Select(MirrorView.MaxWidth));
    }

    [Fact]
    public void AutosaveReadsTheNumberTheEntrysTextBeginsWith()
    {
        // S 005e5bd0 case 25: atol(shown text) · 60; S 005e55b0 case 25: the entry whose number is interval / 60
        Assert.Equal(300, OriginalOptions.AutosaveSecondsOf("5 Minuten"));
        Assert.Equal(0, OriginalOptions.AutosaveSecondsOf("Aus"));
        var texts = new[] { "Off", "5 Minutes", "10 Minutes", "20 Minutes", "30 Minutes", "60 Minutes" };
        Assert.Equal(2, OriginalOptions.AutosaveEntry(600, texts));
        Assert.Equal(0, OriginalOptions.AutosaveEntry(0, texts));
        Assert.Equal(1, OriginalOptions.AutosaveEntry(359, texts));
        Assert.Null(OriginalOptions.AutosaveEntry(90, texts));
    }

    [Fact]
    public void VideoModesListTheSizesFromTheMinimumAndChooseTheCurrentWidth()
    {
        var modes = OriginalOptions.VideoModes(new[] { (800, 600), (1024, 768), (1280, 720), (1280, 1024), (1920, 1080), (1024, 768) }, 1024, 720);
        Assert.Equal(new[] { (1024, 768), (1280, 720), (1280, 1024), (1920, 1080) }, modes);
        // FillVideoModeCombo chooses 1280x1024, then LoadOptionValue the first mode of width 1280
        var (entries, selected) = OriginalOptions.VideoModeEntries(modes, (1280, 1024));
        Assert.Equal(new[] { "1024x768", "1280x720", "1280x1024", "1920x1080" }, entries);
        Assert.Equal(1, selected);
        // a size not listed is appended (to the combo box only) and chosen
        (entries, selected) = OriginalOptions.VideoModeEntries(modes, (1600, 900));
        Assert.Equal("1600x900", entries[^1]);
        Assert.Equal(4, selected);
    }

    // ── every option applies and loads ──

    [Fact]
    public void EveryComboOptionAppliesAndShowsItsEntryAgain()
    {
        var counts = new Dictionary<int, int>
        {
            [OriginalOptions.DisplayMode] = 2, [OriginalOptions.GroundDetail] = 3, [OriginalOptions.ShadowQuality] = 3,
            [OriginalOptions.ShadowDetail] = 3, [OriginalOptions.MirrorStrength] = 3, [OriginalOptions.MirrorQuality] = 3,
            [OriginalOptions.ObjectDetails] = 3, [OriginalOptions.Detail] = 3, [OriginalOptions.TextureQuality] = 3,
            [OriginalOptions.BorderScrolling] = 2, [OriginalOptions.SmartCursor] = 2, [OriginalOptions.FreeCamera] = 2,
            [OriginalOptions.InvertScrolling] = 2, [OriginalOptions.ConnectionType] = 5,
        };
        foreach (var (option, count) in counts)
            for (int i = 0; i < count; i++)
            {
                var t = Targets();
                OriginalOptions.Apply(option, t, i, count);
                Assert.Equal(i, OriginalOptions.Load(option, t, count).Index);
            }
    }

    [Fact]
    public void TheGraphicsEntriesSetTheRendersSettings()
    {
        var t = Targets();
        OriginalOptions.Apply(OriginalOptions.GroundDetail, t, 1, 3);
        Assert.Equal(0.5f, t.Render.GroundDetail);
        OriginalOptions.Apply(OriginalOptions.ShadowQuality, t, 0, 3);
        Assert.False(t.Render.Shadows);
        OriginalOptions.Apply(OriginalOptions.ShadowQuality, t, 2, 3);
        Assert.True(t.Render.Shadows);
        Assert.Equal(2048, t.Render.ShadowMapSize);
        OriginalOptions.Apply(OriginalOptions.ShadowDetail, t, 1, 3);
        Assert.Equal(3, t.Render.ShadowQuality);
        OriginalOptions.Apply(OriginalOptions.MirrorStrength, t, 0, 3);
        Assert.Equal(0, t.Render.ReflectionDetail);
        OriginalOptions.Apply(OriginalOptions.MirrorQuality, t, 1, 3);
        Assert.Equal(0.625f, t.Render.MirrorQuality);
        OriginalOptions.Apply(OriginalOptions.ObjectDetails, t, 1, 3);
        Assert.Equal(BuildingLodMode.ByDistance, t.Render.BuildingLod);
        Assert.Equal(0.5f, t.Render.ObjectDetails);
        OriginalOptions.Apply(OriginalOptions.ObjectDetails, t, 2, 3);
        Assert.Equal(BuildingLodMode.Part0, t.Render.BuildingLod);
        OriginalOptions.Apply(OriginalOptions.TextureQuality, t, 0, 3);
        Assert.Equal(0f, t.Render.TextureQuality);
        OriginalOptions.Apply(OriginalOptions.DisplayMode, t, 0, 2);
        Assert.Equal(WindowMode.Fullscreen, t.Window.Mode);
        OriginalOptions.Apply(OriginalOptions.DisplayMode, t, 1, 2);
        Assert.Equal(WindowMode.Windowed, t.Window.Mode);
        OriginalOptions.Apply(OriginalOptions.VideoMode, t, 1, 2, modes: new[] { (1024, 768), (1280, 1024) });
        Assert.Equal((1280, 1024), (t.Window.Width, t.Window.Height));
    }

    [Fact]
    public void TheSlidersSetTheVolumesAndTheScrollSpeed()
    {
        var t = Targets();
        OriginalOptions.Apply(OriginalOptions.MasterVolume, t, value: 0.5f);
        OriginalOptions.Apply(OriginalOptions.MusicVolume, t, value: 0.25f);
        OriginalOptions.Apply(OriginalOptions.EffectVolume, t, value: 0.75f);
        OriginalOptions.Apply(OriginalOptions.InterfaceVolume, t, value: 0.125f);
        OriginalOptions.Apply(OriginalOptions.ScrollSpeed, t, value: 0.5f);
        Assert.Equal((0.5f, 0.25f, 0.75f, 0.75f, 0.125f, 0.125f), (t.Audio.Master, t.Audio.Music, t.Audio.Effects, t.Audio.Ambience, t.Audio.Interface, t.Audio.Voice));
        Assert.Equal(0.5f, t.User.Get<float>(CoreGameSettings.ScrollSpeedName));
        foreach (var o in new[] { OriginalOptions.MasterVolume, OriginalOptions.MusicVolume, OriginalOptions.EffectVolume, OriginalOptions.InterfaceVolume, OriginalOptions.ScrollSpeed })
            Assert.NotNull(OriginalOptions.Load(o, t).Value);
        // the effects slider shows the effects' volume (the remake's fix of S 005e55b0 case 18), not the ambience's
        t.Audio.Ambience = 0.1f;
        Assert.Equal(0.75f, OriginalOptions.Load(OriginalOptions.EffectVolume, t).Value);
    }

    [Fact]
    public void TheLobbysOptionsAreDisabledWithoutALobbyAndActOnTheGamesSettings()
    {
        var t = Targets();
        for (int o = OriginalOptions.LobbyShadowQuality; o <= OriginalOptions.LobbyInvertMouse; o++)
        {
            var shown = OriginalOptions.Load(o, t, 2);
            Assert.False(shown.Enabled);
            Assert.Null(shown.Index);
        }
        // the lobby's graphics options write the game's settings, which the lobby is drawn with (LobbyGraphics)
        OriginalOptions.Apply(OriginalOptions.LobbyShadowQuality, t, 0, 4);
        Assert.False(t.Render.Shadows);
        OriginalOptions.Apply(OriginalOptions.LobbyMirrorQuality, t, 0, 2);
        Assert.Equal(ReflectionMode.Off, t.Render.Reflections);
        OriginalOptions.Apply(OriginalOptions.LobbyMirrorQuality, t, 1, 2);
        Assert.Equal(ReflectionMode.Planar, t.Render.Reflections);
        OriginalOptions.Apply(OriginalOptions.LobbyShaderDetail, t, 0, 2);
        Assert.False(t.Render.PixelLight);
        OriginalOptions.Apply(OriginalOptions.LobbyObjectDetails, t, 1, 3);
        Assert.Equal(0.5f, t.Render.ObjectDetails);
        Assert.Equal(1, LobbyGraphics.ObjectDetails(t.Render));
        OriginalOptions.Apply(OriginalOptions.LobbyInvertMouse, t, 1, 2);
        Assert.True(t.User.Get<bool>(CoreGameSettings.LobbyInvertMouse));
        var withLobby = Targets(lobby: true);
        Assert.True(OriginalOptions.Load(OriginalOptions.LobbyMirrorQuality, withLobby, 2).Enabled);
        // the game's defaults: planar reflections, every building at part 0 (the top object details)
        Assert.Equal(1, OriginalOptions.Load(OriginalOptions.LobbyMirrorQuality, withLobby, 2).Index);
        Assert.Equal(2, OriginalOptions.Load(OriginalOptions.LobbyObjectDetails, withLobby, 3).Index);
    }

    [Fact]
    public void TheAutosaveEntryStoresMinutesTimesSixty()
    {
        var t = Targets();
        OriginalOptions.Apply(OriginalOptions.Autosave, t, 4, 6, entryText: "30 Minuten");
        Assert.Equal(1800, t.User.Get<int>(CoreGameSettings.AutosaveName));
        Assert.Equal(4, OriginalOptions.Load(OriginalOptions.Autosave, t, 6, new[] { "Aus", "5 Minuten", "10 Minuten", "20 Minuten", "30 Minuten", "60 Minuten" }).Index);
        OriginalOptions.Apply(OriginalOptions.Autosave, t, 0, 6, entryText: "Aus");
        Assert.Equal(0, t.User.Get<int>(CoreGameSettings.AutosaveName));
    }

    [Fact]
    public void CoreGamesUserSettingsHaveTheOriginalsDefaults()
    {
        // UserProfile_ResetSettingsDefaults S 00579c00
        var s = new ModSettings();
        CoreGameSettings.DeclareAll(s);
        Assert.Equal(0.25f, s.Get<float>(CoreGameSettings.ScrollSpeedName));
        Assert.True(s.Get<bool>(CoreGameSettings.BorderScrollingName));
        Assert.False(s.Get<bool>(CoreGameSettings.InvertScrollingName));
        Assert.False(s.Get<bool>(CoreGameSettings.InvertLookName));
        Assert.True(s.Get<bool>(CoreGameSettings.SmartCursorName));
        Assert.Equal(600, s.Get<int>(CoreGameSettings.AutosaveName));
        Assert.False(s.Get<bool>(CoreGameSettings.LobbyInvertMouse));
        Assert.Equal(3, new NetworkSettings().ConnectionType);
        Assert.All(s.Declarations, d => Assert.Equal(SettingScope.User, d.Scope));
        // a choice outside its list or a number outside its range is refused
        Assert.Throws<ArgumentException>(() => s.Set(CoreGameSettings.CameraStyle, "Fisheye"));
        Assert.Throws<ArgumentException>(() => s.Set(CoreGameSettings.ScrollSpeedName, 2f));
        s.SetValues(new[] { (CoreGameSettings.ScrollSpeedName, "9") });
        Assert.Equal(0.25f, s.Get<float>(CoreGameSettings.ScrollSpeedName));
    }

    // ── the tabs ──

    [Fact]
    public void TheGroupsStandOnTheOriginalsRowGrid()
    {
        // menuoptions.xml: the bars at 34 (two rows), 190, 300, ... : 156 for two rows, 110 for one; the remake's page starts at 10
        Assert.Equal(10f + 156f + 110f, OptionsLayout.ContentHeight(new[] { 2, 1 }));
        Assert.Equal((450f, 50f), OptionsLayout.Cell(9));
        Assert.Equal("audioBase", OptionsLayout.BaseName("barAudio"));
        Assert.Equal("videoLobbyBase", OptionsLayout.BaseName("barVideoLobby"));
        // a slider (130 wide) in the sixth column ends inside the 940 page: 20 + 5 · 150 + 130
        Assert.True(20 + OptionsLayout.Cell(5).X + 130 <= 940);
    }

    [Fact]
    public void TheLayoutsBarsHaveTheirRows()
    {
        var doc = Converted(OptionsPanel.LayoutFile);
        if (doc is null) return;
        Assert.Equal(new[] { 2, 1, 1, 1, 1, 1 }, OptionsLayout.OriginalBars.Select(b => OptionsLayout.Rows(doc.Root!.Element(b)!)));
    }

    static ModSettings Mods()
    {
        var s = new ModSettings();
        s.SetTitle("core.game", "Base game");
        s.Declare("core.game", new CoreGameSettings());
        // a mod with a startup switch, on the game tab
        s.SetTitle("example", "Example");
        s.Declare("example", new StartupSwitch());
        return s;
    }

    sealed class StartupSwitch : ISettingsStage
    {
        public void Declare(ModSettings s)
        {
            s.Section("example", tab: CoreGameSettings.GameTab);
            s.Bool("example.switch", true, SettingScope.Startup, "An example switch");
        }
    }

    static readonly string[] Actions =
    {
        CameraActions.Forward, CameraActions.Back, CameraActions.Left, CameraActions.Right, CameraActions.TurnLeft, CameraActions.TurnRight,
        CameraActions.ZoomIn, CameraActions.ZoomOut, CameraActions.Drag, CameraActions.Orbit, CameraActions.ResetOrientation,
        MatchCamera.Up, MatchCamera.Down, MatchCamera.Left, MatchCamera.Right, MatchCamera.TurnRight, MatchCamera.TurnLeft, MatchCamera.ZoomIn,
        MatchCamera.ZoomOut, MatchCamera.Home, MatchCamera.Drag, MatchCamera.Look, CurrentMatch.PauseAction, CurrentMatch.SpeedAction,
        CurrentMatch.SaveAction, HudFrame.OptionsAction, HudFrame.StatisticsAction, HudFrame.QuestsAction,
    };

    [Fact]
    public void AControlsTipIsItsSettingsElseItsLabels()
    {
        var plan = Plan();
        if (plan is null) return;
        // an original control keeps the original's label; its tip is its setting's
        var invert = "!" + CoreGameSettings.InvertScrollingName + ".tip";
        Assert.Equal(invert, plan.TipKey(CoreGameSettings.OriginalControls[CoreGameSettings.InvertScrollingName], "!INVERT SCROLLING",
            k => k == invert || k == "!INVERT SCROLLING.tip"));
        // an engine setting's tip by its text key
        var (name, setting) = plan.Controls.Select(c => (c.Name, EngineOptions.SettingOf(c.Settings[0])?.Setting))
            .First(c => c.Setting is not null);
        Assert.Equal(setting!.TextKey + ".tip", plan.TipKey(name, "!some.label", k => k == setting.TextKey + ".tip"));
        // without a setting's tip the label's, without that the label
        Assert.Equal("!some.label.tip", plan.TipKey(name, "!some.label", k => k == "!some.label.tip"));
        Assert.Equal("!some.label", plan.TipKey(name, "!some.label", _ => false));
        Assert.Equal("!some.label", plan.TipKey("noSuchControl", "!some.label", _ => false));
    }

    static OptionsPlan? Plan(ModSettings? mods = null)
    {
        var options = Converted(OptionsPanel.LayoutFile);
        var settings = Converted(OptionsPanel.TabsLayoutFile);
        if (options is null || settings is null) return null;
        return OptionsLayout.Plan(new OptionsSources
        {
            Options = options, Settings = settings, Mods = mods ?? Mods(), Actions = Actions, Languages = new[] { "Deutsch (de)", "English (en)" },
            Screens = new[] { "!engine.window.screen.auto", "1: 1920x1080" }, HasText = _ => false,
        });
    }

    [Fact]
    public void EverySettingHasExactlyOneControl()
    {
        var plan = Plan();
        if (plan is null) return;
        var shown = plan.Controls.SelectMany(c => c.Settings).ToList();
        // no setting twice
        Assert.Empty(shown.GroupBy(x => x).Where(g => g.Count() > 1).Select(g => g.Key));
        // every setting of the engine's sections and the mods, but those the options leave out, and the graphics preset
        static IEnumerable<string> Of<T>(params string[] except) where T : SettingsSection =>
            SettingsSchema.Of<T>().Settings.Select(s => s.Name).Except(except).Select(n => $"{typeof(T).Name}.{n}");
        var expected = Of<RenderSettings>(EngineOptions.NotShownRender.ToArray())
            .Concat(Of<WindowSettings>()).Concat(Of<AudioSettings>()).Concat(Of<InterfaceSettings>())
            .Concat(Of<UpdateSettings>(nameof(UpdateSettings.Skipped)))
            .Append(EngineOptions.Language).Append(EngineOptions.Preset)
            .Concat(Actions.Select(a => "input:" + a))
            .Concat(Mods().Declarations.Select(d => d.Name).Except(CoreGameSettings.NotShown))
            .ToHashSet();
        Assert.Equal(expected.OrderBy(x => x), shown.OrderBy(x => x));
        // the network line is stored only
        Assert.DoesNotContain(shown, x => x.StartsWith("NetworkSettings.", StringComparison.Ordinal));
        // every control's name is unique across the tabs
        Assert.Equal(plan.Controls.Count, plan.Controls.Select(c => c.Name).Distinct().Count());
    }

    [Fact]
    public void ThePresetStandsInTheVideoGroupBesideTheSettingsItSets()
    {
        var plan = Plan();
        if (plan is null) return;
        // the original's VIDEO group: the window's controls (the original's cVideoMode first), the preset, then the scaling and
        // the anti-aliasing
        var video = plan.Tabs.Single(t => t.Name == "display").Bars.Single(b => b.Name.LocalName == "barVideo");
        var controls = video.Element(OptionsLayout.BaseName("barVideo"))!.Elements().Where(e => e.Attribute("controltype") is not null)
            .Select(e => e.Name.LocalName).ToList();
        Assert.Equal("cVideoMode", controls[0]);
        Assert.Equal(OptionsLayout.PresetControl, controls[5]);
        Assert.Equal("gfxRenderScale", controls[6]);
        // the preset's entries: the five presets
        var preset = plan.Document.Descendants(OptionsLayout.PresetControl).Single();
        Assert.Equal("5", (string?)preset.Attribute("size"));
        Assert.Equal(GraphicsPresets.All[0].TitleKey, (string?)preset.Attribute("string0"));
        // every setting a preset sets has its own control too (there is no view of presets only)
        var shown = plan.Controls.SelectMany(c => c.Settings).ToHashSet();
        foreach (var (setting, _) in GraphicsPresets.All.SelectMany(p => p.Values).DistinctBy(v => v.Setting))
            if (!EngineOptions.NotShownRender.Contains(setting)) Assert.Contains(EngineOptions.Item<RenderSettings>(setting), shown);
    }

    [Fact]
    public void EachOriginalOptionIsShownOnceOrHasItsReason()
    {
        var plan = Plan();
        if (plan is null) return;
        Assert.Equal(OriginalOptions.Names.OrderBy(n => n), OptionsLayout.OriginalPlaces.Keys.OrderBy(n => n));
        var names = plan.Controls.Select(c => c.Name).ToHashSet();
        foreach (var (name, place) in OptionsLayout.OriginalPlaces)
        {
            if (place.StartsWith("shown", StringComparison.Ordinal))
            {
                Assert.Contains(name, names);
                // on the tab it names
                var tab = place["shown: ".Length..].Split(' ')[0];
                Assert.Contains(plan.Tabs.Single(t => t.Name == tab).Bars, b => b.Descendants(name).Any());
            }
            else Assert.DoesNotContain(name, names);
            // a remake control that stands for it is there
            if (place.StartsWith("the remake's ", StringComparison.Ordinal))
                foreach (var c in place["the remake's ".Length..].Split(" and "))
                    Assert.Contains(c, names);
        }
        // the effects and interface sliders show their own category only
        Assert.Equal(new[] { "AudioSettings.Effects" }, plan.Controls.Single(c => c.Name == "effectVol").Settings);
        Assert.Equal(new[] { "AudioSettings.Interface" }, plan.Controls.Single(c => c.Name == "interfaceVol").Settings);
    }

    [Fact]
    public void TheTabsAreTheTemplatesAndFitTheirPages()
    {
        var plan = Plan();
        if (plan is null) return;
        Assert.Equal(new[] { "display", "graphics", "audio", "keys", "game", "multiplayer" }, plan.Tabs.Select(t => t.Name));
        Assert.Equal((940f, 670f), plan.PageSize);
        Assert.Equal(plan.Tabs.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), (string?)plan.TabControl!.Attribute("count"));
        Assert.Equal("tabControl", (string?)plan.TabControl.Attribute("template"));
        Assert.All(plan.Tabs, t => Assert.True(t.ContentHeight <= plan.PageSize.Height, $"{t.Name}: {t.ContentHeight}"));
        // the original's groups that stay keep their titles; the sections stand in insertion order: the engine's, the mods', the
        // key bindings
        var bars = plan.Tabs.ToDictionary(t => t.Name, t => t.Bars.Select(b => b.Name.LocalName).ToList());
        Assert.Equal(new[] { "barVideo", "barEffects", "barPerformance" }, bars["display"]);
        Assert.Equal(new[] { "barLandscape", "barObjects", "barShadows", "barWater" }, bars["graphics"]);
        Assert.Equal(new[] { "barAudio" }, bars["audio"]);
        Assert.Equal(new[] { "barInput", "barKeys", "barKeys_core_game" }, bars["keys"]);
        Assert.Equal(new[] { "barInterface", "barUpdates", "barGame", "barExample" }, bars["game"]);
        Assert.Equal("!VIDEO", plan.Tabs[0].Bars[0].Element("desc")!.Element("text")!.Attribute("content")!.Value);
        Assert.Contains(plan.Tabs[0].Bars[0].Descendants(), e => e.Name.LocalName == "cVideoMode");
        // the original's input controls in their original order, core.game's own after them
        var keys = plan.Tabs.Single(t => t.Name == "keys");
        var input = keys.Bars[0].Element("inputBase")!.Elements().Where(e => e.Attribute("controltype") is not null).Select(e => e.Name.LocalName);
        Assert.Equal(new[] { "sScrollSpeed", "cInvertScrolling", "cBorderScrolling", "cSmartCursor", "cFreeCamera", "modcore_game_camera_style", "modcore_game_camera_zoom" }, input);
        // the example mod's startup switch under the note
        var example = plan.Tabs.Single(t => t.Name == "game").Bars.Single(b => b.Name.LocalName == "barExample").Element("exampleBase")!.Elements().Where(e => e.Attribute("controltype") is not null).Select(e => e.Name.LocalName);
        Assert.Equal(new[] { "noteStartup0", "modexample_switch" }, example);
        // core.game's network settings on a tab of their own: the callsign and the host port as edit fields, the public switch
        var multiplayer = plan.Tabs.Single(t => t.Name == "multiplayer").Bars.Single().Descendants()
            .Where(e => e.Attribute("controltype") is not null && e.Name.LocalName.StartsWith("mod", StringComparison.Ordinal)).ToList();
        Assert.Equal(new[] { "modcore_game_multiplayer_callsign", "modcore_game_multiplayer_port", "modcore_game_multiplayer_public" },
            multiplayer.Select(e => e.Name.LocalName));
        Assert.Equal(new[] { "editex", "editex" }, multiplayer.Take(2).Select(e => (string?)e.Attribute("controltype")));
    }

    sealed class TabOfItsOwn(string name) : ISettingsStage
    {
        public void Declare(ModSettings s) => s.Bool(name + ".on", true, SettingScope.User);
    }

    [Fact]
    public void TabsBeyondTheTemplatesEightGoOnAlongItsRow()
    {
        var mods = Mods();
        var extra = new[] { "one", "two", "three", "four", "five" };
        foreach (var m in extra)
        {
            mods.SetTitle(m, m);
            mods.Declare(m, new TabOfItsOwn(m));
        }
        var plan = Plan(mods);
        if (plan is null) return;
        Assert.Equal(11, plan.Tabs.Count);
        Assert.Equal(extra, plan.Tabs.Skip(6).Select(t => t.Name));
        var button = plan.TabControl!.Element("tabButton9")!;
        Assert.Equal("tabButton", (string?)button.Attribute("template"));
        Assert.Equal("815 0", (string?)button.Element("deployment")!.Attribute("pos"));
        Assert.Equal("tabBox", (string?)plan.TabControl.Element("tab8")!.Attribute("template"));
        Assert.Null(plan.TabControl.Element("tabButton7")!.Attribute("template"));
    }

    [Fact]
    public void ATabIsFoundByItsNameAnAliasOrAGroup()
    {
        var plan = Plan();
        if (plan is null) return;
        Assert.Equal(0, plan.TabOf("display"));
        Assert.Equal(0, plan.TabOf("video"));
        Assert.Equal(0, plan.TabOf("window"));
        // the former tabs' names open the tab their settings went to
        Assert.Equal(0, plan.TabOf("quality"));
        Assert.Equal(1, plan.TabOf("shadows"));
        Assert.Equal(1, plan.TabOf("graphics"));
        Assert.Equal(1, plan.TabOf("water"));
        Assert.Equal(2, plan.TabOf("audio"));
        Assert.Equal(2, plan.TabOf("sound"));
        Assert.Equal(3, plan.TabOf("keys"));
        Assert.Equal(3, plan.TabOf("input"));
        Assert.Equal(3, plan.TabOf("barInput"));
        Assert.Equal(4, plan.TabOf("interface"));
        Assert.Equal(4, plan.TabOf("language"));
        Assert.Equal(4, plan.TabOf("game"));
        Assert.Equal(4, plan.TabOf("example"));
        Assert.Equal(5, plan.TabOf("multiplayer"));
        Assert.Equal(-1, plan.TabOf("lobby"));
        Assert.Equal(-1, plan.TabOf("mods"));
        // without mod settings the engine's tabs only: the game tab holds the interface
        var bare = Plan(new ModSettings());
        Assert.Equal(new[] { "display", "graphics", "audio", "keys", "game" }, bare!.Tabs.Select(t => t.Name));
    }

    // ── the original's match camera ──

    sealed class FlatGround(float height = 0f, int size = 64) : ICameraTerrain
    {
        public int VertexWidth => size;
        public int VertexHeight => size;
        public float SeaLevelHeight => -50f;
        public float GroundHeight(float x, float z) => height;
        public (int X, int Y) NearestVertex(Vector3 p) =>
            MapCameraTerrain.Nearest(p, 1.5f, 1.2990375f, 0f, 0f, size, size, (_, _) => height);
    }

    [Fact]
    public void TheScrollStepIsTheSquaredSpeedTimesTheFrame()
    {
        // S 00786e70: (5 s)² · min(25 dt, 1); the default 0.25 moves 2 v = 3.125 units a frame from 25 Hz on
        Assert.Equal(1.5625f, CameraRules.ScrollStep(0.25f, 0.04f), 5);
        Assert.Equal(1.5625f, CameraRules.ScrollStep(0.25f, 0.5f), 5);
        Assert.Equal(0.78125f, CameraRules.ScrollStep(0.25f, 0.02f), 5);
    }

    [Fact]
    public void FocusingPutsTheFocusBeforeTheCellAndTheEyeAtTheZoomsDistance()
    {
        var c = new CameraRules(new FlatGround());
        c.FocusOn(new Vector3(30, 0, 30));
        Assert.Equal(30f, c.Focus.X);
        Assert.Equal(12f, c.Focus.Z, 4);
        // the focus height: the ground (0) is above the water + 5, plus 5
        Assert.Equal(5f, c.Focus.Y);
        for (int i = 0; i < 200; i++) c.Update(new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        // zoom 3: 3 · 0.3 · 70 = 63 units at rest (21 per step)
        Assert.Equal(63f, c.Eye.DistanceTo(c.Focus), 0);
    }

    [Fact]
    public void TheWheelStepsTheZoomBetween0AndTheMaximum()
    {
        var c = new CameraRules(new FlatGround());
        for (int i = 0; i < 6; i++) c.WheelDown();
        Assert.Equal(4f, c.ZoomTarget);
        for (int i = 0; i < 6; i++) c.WheelUp();
        Assert.Equal(0f, c.ZoomTarget);
    }

    [Fact]
    public void InsertAndDeleteTurnInThreePositions()
    {
        // HandleKeyDown S 00787790
        var c = new CameraRules(new FlatGround());
        c.TurnDelete();
        Assert.Equal(1.5f, c.YawTarget);
        c.TurnInsert();
        Assert.Equal(0f, c.YawTarget);
        c.TurnInsert();
        Assert.Equal(-1.5f, c.YawTarget);
        c.TurnDelete();
        Assert.Equal(0f, c.YawTarget);
    }

    [Fact]
    public void TheEdgesScrollOnlyWithBorderScrollingAndTheMouseOverTheWindow()
    {
        var input = new CameraInput { Dt = 0.04f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768), Mouse = new Vector2(0, 400), Foreground = true, MouseKnown = true };
        var c = new CameraRules(new FlatGround());
        c.FocusOn(new Vector3(40, 0, 40));
        float x = c.Focus.X;
        c.Update(input with { BorderScrolling = false });
        Assert.Equal(x, c.Focus.X);
        c.Update(input with { BorderScrolling = true, MouseKnown = false });
        Assert.Equal(x, c.Focus.X);
        c.Update(input with { BorderScrolling = true });
        // the left edge strafes left by 2 v (the view looks along +z)
        Assert.Equal(x - 3.125f, c.Focus.X, 3);
    }

    [Fact]
    public void TheMiddleDragMovesByTheMouseAndInvertScrollingTurnsIt()
    {
        var input = new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768), Middle = true, MouseDelta = new Vector2(0.01f, 0) };
        var a = new CameraRules(new FlatGround());
        a.FocusOn(new Vector3(40, 0, 40));
        var b = new CameraRules(new FlatGround());
        b.FocusOn(new Vector3(40, 0, 40));
        float x = a.Focus.X;
        var cursor = a.Update(input);
        b.Update(input with { InvertScrolling = true });
        // k = (10 s)² = 6.25; Strafe(dx · k · 40) moves 2 · 2.5 = 5 units
        Assert.Equal(x + 5f, a.Focus.X, 3);
        Assert.Equal(x - 5f, b.Focus.X, 3);
        Assert.Equal(new CursorRequest(false, true), cursor);
    }

    [Fact]
    public void TheRightButtonLooksAroundAndInvertMouseTurnsTheTilt()
    {
        var a = new CameraRules(new FlatGround());
        var b = new CameraRules(new FlatGround());
        a.FocusOn(new Vector3(40, 0, 40));
        b.FocusOn(new Vector3(40, 0, 40));
        var down = new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, RightButton = true };
        a.Update(down);
        b.Update(down);
        Assert.Equal(CameraRules.CameraMode.LookAround, a.Mode);
        float y = a.LookDirTarget.Y;
        a.Update(down with { MouseDelta = new Vector2(0, 0.01f) });
        b.Update(down with { MouseDelta = new Vector2(0, 0.01f), InvertLook = true });
        Assert.True(a.LookDirTarget.Y > y);
        Assert.True(b.LookDirTarget.Y < y);
        a.Update(down with { RightButton = false });
        Assert.Equal(CameraRules.CameraMode.Standard, a.Mode);
    }

    [Fact]
    public void TheFocusStopsBeforeTheMapsOutermostVertices()
    {
        // SetFocusPointClamped S 007851c0: a point whose nearest vertex is on the border keeps the old x
        var c = new CameraRules(new FlatGround(size: 16));
        c.FocusOn(new Vector3(6, 0, 28));
        float x = c.Focus.X;
        c.SetFocusClamped(new Vector3(-5, 0, c.Focus.Z));
        Assert.Equal(x, c.Focus.X);
    }

    [Fact]
    public void TheNearestVertexIsThreeDimensional()
    {
        // FindNearestVertex S 00687570: the odd rows shifted by half a step
        Assert.Equal((2, 2), MapCameraTerrain.Nearest(new Vector3(3.1f, 0, 2.6f), 1.5f, 1.3f, 0f, 0f, 16, 16, (_, _) => 0f));
        Assert.Equal((2, 1), MapCameraTerrain.Nearest(new Vector3(3.8f, 0, 1.3f), 1.5f, 1.3f, 0f, 0f, 16, 16, (_, _) => 0f));
    }

    // ── the unlocked zoom and the reset of the orientation ──

    [Fact]
    public void TheUnlockedWheelZoomsFromTheNearestToTheFreeCamerasFarthest()
    {
        var c = new CameraRules(new FlatGround());
        c.SetZoomMode(true);
        Assert.Equal(3000f, c.UnlockedZoomMax * 0.3f * c.DistanceScale, 2);
        float last = c.ZoomTarget;
        c.WheelDown();
        // a notch: the step 0.25 or 12 %, whichever is more
        Assert.Equal(3f * 1.12f, c.ZoomTarget, 5);
        for (int i = 0; i < 200; i++) c.WheelDown();
        Assert.Equal(c.UnlockedZoomMax, c.ZoomTarget);
        for (int i = 0; i < 400; i++)
        {
            last = c.ZoomTarget;
            c.WheelUp();
            Assert.True(c.ZoomTarget < last || last == 0f);
        }
        Assert.Equal(0f, c.ZoomTarget);
        c.WheelDown();
        Assert.Equal(0.25f, c.ZoomTarget);
        // the eye's distance at rest follows the zoom: 21 per unit
        c.ZoomTarget = 10f;
        c.FocusOn(new Vector3(40, 0, 40));
        for (int i = 0; i < 400; i++) c.Update(new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        Assert.Equal(210f, c.Eye.DistanceTo(c.Focus), 1);
    }

    [Fact]
    public void TheUnlockedTiltIsTheOriginalsAtTheStepsAndContinuousBetween()
    {
        for (int z = 0; z <= 4; z++) Assert.Equal(CameraRules.StepTilt(z), CameraRules.TiltOf(z), 6);
        Assert.Equal(-0.55f, CameraRules.TiltOf(0.5f), 6);
        Assert.Equal(-0.7f, CameraRules.TiltOf(1.5f), 6);
        Assert.Equal(-0.8f, CameraRules.TiltOf(140f));
        float prev = CameraRules.TiltOf(0f);
        for (float z = 0.001f; z < 10f; z += 0.001f)
        {
            float t = CameraRules.TiltOf(z);
            Assert.True(MathF.Abs(t - prev) < 0.001f, $"jump at {z}");
            Assert.True(t <= prev + 1e-6f);
            prev = t;
        }
        // the view settles on the tilt of the eased zoom
        var c = new CameraRules(new FlatGround());
        c.SetZoomMode(true);
        c.FocusOn(new Vector3(40, 0, 40));
        c.ZoomTarget = 1.5f;
        for (int i = 0; i < 400; i++) c.Update(new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        Assert.Equal(-0.7f, c.LookDirTarget.Y, 4);
    }

    [Fact]
    public void TheStepModeIsTheOriginalsAndLockingTakesTheNearestStep()
    {
        var c = new CameraRules(new FlatGround());
        Assert.False(c.Unlocked);
        c.FocusOn(new Vector3(40, 0, 40));
        for (int i = 0; i < 400; i++) c.Update(new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) });
        // zoom 3 at rest: the tilt of step 2..4 and 63 units
        Assert.Equal(-0.8f, c.LookDirTarget.Y, 4);
        c.SetZoomMode(true);
        c.ZoomTarget = 7.3f;
        c.SetZoomMode(false);
        Assert.Equal(4f, c.ZoomTarget);
        c.SetZoomMode(true);
        c.ZoomTarget = 1.5f;
        c.SetZoomMode(false);
        Assert.Equal(2f, c.ZoomTarget);
        c.WheelUp();
        Assert.Equal(1f, c.ZoomTarget);
    }

    [Fact]
    public void ResettingTheOrientationTurnsBackAndKeepsTheZoomAndTheFocus()
    {
        var c = new CameraRules(new FlatGround());
        c.SetZoomMode(true);
        c.FocusOn(new Vector3(40, 0, 40));
        c.ZoomTarget = c.ZoomCurrent = 1.5f;
        var input = new CameraInput { Dt = 0.02f, ScrollSpeed = 0.25f, Screen = new Vector2(1024, 768) };
        c.TurnDelete();
        for (int i = 0; i < 200; i++) c.Update(input);
        Assert.Equal(1.5f, c.YawCurrent, 3);
        var focus = c.Focus;
        c.ResetOrientation();
        Assert.Equal(0f, c.YawTarget);
        Assert.Equal(0f, c.LookDirTarget.X);
        Assert.Equal(-0.7f, c.LookDirTarget.Y, 5);
        Assert.Equal(MathF.Sqrt(1f - 0.49f), c.LookDirTarget.Z, 5);
        for (int i = 0; i < 200; i++) c.Update(input);
        Assert.Equal(0f, c.YawCurrent, 3);
        Assert.Equal(1.5f, c.ZoomTarget);
        Assert.Equal(1.5f, c.ZoomCurrent);
        Assert.Equal(focus.X, c.Focus.X, 3);
        Assert.Equal(focus.Z, c.Focus.Z, 3);
        // after the reset Insert and Delete turn as from the start
        c.TurnInsert();
        Assert.Equal(-1.5f, c.YawTarget);
        // the look-around mode keeps its view
        c.Update(input with { RightButton = true });
        var look = c.LookDirTarget;
        c.ResetOrientation();
        Assert.Equal(look, c.LookDirTarget);
    }

    // ── the autosave ──

    [Fact]
    public void TheAutosaveIsDueAfterMoreThanItsInterval()
    {
        // nGame::Autosave::Update S 0078b040
        var t = new AutosaveTimer();
        Assert.False(t.Due(600, true, 100f));
        Assert.Equal(100f, t.LastSave);
        Assert.False(t.Due(600, true, 700f));
        Assert.True(t.Due(600, true, 700.5f));
        Assert.Equal(700.5f, t.LastSave);
        Assert.False(new AutosaveTimer().Due(0, true, 5f));
        var network = new AutosaveTimer();
        Assert.False(network.Due(600, false, 5f));
        Assert.False(network.Due(600, false, 9000f));
    }
}
