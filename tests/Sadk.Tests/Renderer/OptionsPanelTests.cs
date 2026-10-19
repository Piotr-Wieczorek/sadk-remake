using System.Xml.Linq;
using Core.Game.Rendering;
using Core.Game.Rendering.Camera;
using Core.Game.Rendering.Options;
using Godot;
using Sadk.Engine.Mods;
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
            Interface = new InterfaceSettings(), User = user, LobbyExists = lobby, DisplaySize = (1600, 900),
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
    public void TheLobbysOptionsAreDisabledWithoutALobbyAndStoreTheirValue()
    {
        var t = Targets();
        for (int o = OriginalOptions.LobbyShadowQuality; o <= OriginalOptions.LobbyInvertMouse; o++)
        {
            var shown = OriginalOptions.Load(o, t, 2);
            Assert.False(shown.Enabled);
            Assert.Null(shown.Index);
        }
        OriginalOptions.Apply(OriginalOptions.LobbyShadowQuality, t, 3, 4);
        OriginalOptions.Apply(OriginalOptions.LobbyInvertMouse, t, 1, 2);
        Assert.Equal(3, t.User.Get<int>(CoreGameSettings.LobbyShadows));
        Assert.True(t.User.Get<bool>(CoreGameSettings.LobbyInvertMouse));
        var withLobby = Targets(lobby: true);
        Assert.True(OriginalOptions.Load(OriginalOptions.LobbyMirrorQuality, withLobby, 2).Enabled);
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
        Assert.Equal(0, s.Get<int>(CoreGameSettings.LobbyShadows));
        Assert.Equal(3, new NetworkSettings().ConnectionType);
        Assert.All(s.Declarations, d => Assert.Equal(SettingScope.User, d.Scope));
        // a choice outside its list or a number outside its range is refused
        Assert.Throws<ArgumentException>(() => s.Set(CoreGameSettings.CameraStyle, "Fisheye"));
        Assert.Throws<ArgumentException>(() => s.Set(CoreGameSettings.ScrollSpeedName, 2f));
        s.SetValues(new[] { (CoreGameSettings.LobbyShadows, "9") });
        Assert.Equal(0, s.Get<int>(CoreGameSettings.LobbyShadows));
    }

    // ── the layout ──

    [Fact]
    public void TheGroupsStandOnTheOriginalsBars()
    {
        // menuoptions.xml: the bars at 34 (two rows), 190, 300, 410, 520, 630
        Assert.Equal(new[] { 34f, 190f, 300f, 410f, 520f, 630f }, OptionsLayout.BarPositions(new[] { 2, 1, 1, 1, 1, 1 }));
        Assert.Equal((480f, 50f), OptionsLayout.Cell(9));
        Assert.Equal("audioBase", OptionsLayout.BaseName("barAudio"));
        Assert.Equal("videoLobbyBase", OptionsLayout.BaseName("barVideoLobby"));
        Assert.Equal("barGraphics", OptionsLayout.Tabs["graphics"]);
        Assert.All(OptionsLayout.Tabs.Values, b => Assert.Contains(b, OptionsLayout.BarOrder));
    }

    [Fact]
    public void TheLayoutsBarsHaveTheirRows()
    {
        var doc = Converted(OptionsPanel.LayoutFile);
        if (doc is null) return;
        Assert.Equal(new[] { 2, 1, 1, 1, 1, 1 }, OptionsLayout.OriginalBars.Select(b => OptionsLayout.Rows(doc.Root!.Element(b)!)));
        var ys = OptionsLayout.OriginalBars.Select(b => float.Parse(doc.Root!.Element(b)!.Element("deployment")!.Attribute("pos")!.Value.Split(' ')[1],
            System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(new[] { 34f, 630f, 520f, 410f, 300f, 190f }.OrderBy(v => v), ys.OrderBy(v => v));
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
