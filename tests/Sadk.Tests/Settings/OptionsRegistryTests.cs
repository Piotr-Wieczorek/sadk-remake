using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The options' tabs and sections (<see cref="OptionsRegistry"/>, docs/remake/mods.md §6.2 "Where a mod's settings show") and the
/// graphics presets (<see cref="GraphicsPresets"/>, renderer.md §19; <c>Settings::ApplyQualityPreset</c> S 00695860).
/// </summary>
public sealed class OptionsRegistryTests
{
    sealed class Stage(Action<ModSettings> declare) : ISettingsStage
    {
        public void Declare(ModSettings settings) => declare(settings);
    }

    static ModSettings Declared(params (string Mod, Action<ModSettings> Declare)[] mods)
    {
        var s = new ModSettings();
        foreach (var (mod, declare) in mods)
        {
            s.SetTitle(mod, "Title of " + mod);
            s.Declare(mod, new Stage(declare));
        }
        return s;
    }

    static OptionsRegistry Build(ModSettings mods) => EngineOptions.Build(mods, new[] { "engine.camera.forward", "a.toggle" });

    [Fact]
    public void TheEnginesTabsComeFirstAndHaveNoModsTab()
    {
        var r = Build(new ModSettings());
        Assert.Equal(new[] { "display", "graphics", "audio", "keys", "game" }, r.Tabs.Select(t => t.Id));
        Assert.All(r.Tabs, t => Assert.Equal(OptionsRegistry.Engine, t.Owner));
        // every tab shows: there is no simple view that hides some
        Assert.Equal(r.Tabs.Select(t => t.Id), r.Shown().Select(t => t.Id));
        Assert.Equal(new[] { "video", "effects", "performance" }, r.SectionsOf("display").Select(s => s.Id));
        Assert.Equal(new[] { "landscape", "objects", "shadows", "water" }, r.SectionsOf("graphics").Select(s => s.Id));
        Assert.Equal(new[] { "interface", "updates" }, r.SectionsOf("game").Select(s => s.Id));
        // the original's VIDEO group: the window, then the preset, then the picture settings it sets
        var video = r.Sections.Single(s => s.Id == "video").Items;
        Assert.Equal(EngineOptions.WindowSize, video[0]);
        Assert.Equal(EngineOptions.Preset, video[5]);
        Assert.Equal(EngineOptions.Item<RenderSettings>(nameof(RenderSettings.RenderScale)), video[6]);
        // a key binding of an action of no known mod: a section titled by its first name part
        Assert.Equal(new[] { "keys", "keys.a" }, r.SectionsOf("keys").Select(s => s.Id));
    }

    [Fact]
    public void AModsSectionsStandInTheTabsItNamesInInsertionOrder()
    {
        var mods = Declared(
            ("a", s =>
            {
                s.Section("camera", "!a.camera", tab: "keys");
                s.Bool("shake", true, SettingScope.User);
                // a tab of b's, which loads later
                s.Section("trade", tab: "b.tab");
                s.Int("margin", 3, SettingScope.User);
                s.Int("seed", 1, SettingScope.Startup);
            }),
            ("b", s =>
            {
                s.Tab("b.tab", "!b.tab");
                s.Section("b", tab: "b.tab");
                s.Bool("x", false, SettingScope.User);
                s.Section("camera", tab: "keys");
                s.Bool("y", false, SettingScope.User);
            }));
        var r = Build(mods);
        Assert.Equal("b.tab", r.Tabs[^1].Id);
        Assert.Equal("b", r.Tabs[^1].Owner);
        // the mods' sections in load order, then the key bindings; a section id taken already gets its mod's id
        Assert.Equal(new[] { "camera", "b.camera", "keys", "keys.a" }, r.SectionsOf("keys").Select(s => s.Id));
        Assert.Equal(new[] { "a.shake" }, r.Sections.Single(s => s.Id == "camera").Items);
        Assert.Equal("!a.camera", r.Sections.Single(s => s.Id == "camera").TitleKey);
        Assert.Equal(new[] { "trade", "b" }, r.SectionsOf("b.tab").Select(s => s.Id));
        // the startup setting stands in its section with the user settings (the screens put it under the note)
        Assert.Equal(new[] { "a.margin", "a.seed" }, r.Sections.Single(s => s.Id == "trade").Items);
        // without a title: the mod's
        Assert.Equal("Title of a", r.Sections.Single(s => s.Id == "trade").TitleKey);
        Assert.Empty(r.Problems);
    }

    [Fact]
    public void AModThatNamesNoPlaceGetsATabOfItsOwn()
    {
        var mods = Declared(
            ("plain", s => s.Bool("on", true, SettingScope.User)),
            ("lost", s =>
            {
                s.Section("lost", tab: "nowhere");
                s.Bool("on", true, SettingScope.User);
            }));
        var r = Build(mods);
        Assert.Equal(new[] { "plain", "lost" }, r.Tabs.Skip(5).Select(t => t.Id));
        Assert.Equal("Title of plain", r.Tab("plain")!.TitleKey);
        Assert.Equal(new[] { "plain.on" }, r.SectionsOf("plain").Single().Items);
        Assert.Equal(new[] { "lost.on" }, r.SectionsOf("lost").Single().Items);
    }

    [Fact]
    public void UnlistedSettingsAreLeftOutAndMatchSettingsListed()
    {
        var mods = Declared(("m", s =>
        {
            s.Section("look", tab: "graphics");
            s.Bool("glow", true, SettingScope.User);
            s.Unlisted();
            s.Int("stored", 0, SettingScope.User);
            s.Section("rules", tab: "game");
            s.Int("speed", 2, SettingScope.Match);
        }));
        var r = Build(mods);
        Assert.Equal(new[] { "landscape", "objects", "shadows", "water", "look" }, r.SectionsOf("graphics").Select(s => s.Id));
        Assert.DoesNotContain(r.Sections, s => s.Items.Contains("m.stored"));
        // a section of match settings is shown: outside a match it sets a new match's value, in one it sends the match's command
        Assert.Equal(new[] { "interface", "updates", "rules" }, r.SectionsOf("game").Select(s => s.Id));
        Assert.Contains(r.Sections, s => s.Id == "rules" && s.Items.Contains("m.speed"));
        Assert.True(mods.Has("m.stored"));
    }

    [Fact]
    public void AModSectionThatTakesTheKeyBindingsIdLeavesThemAnother()
    {
        var r = Build(Declared(("m", s =>
        {
            s.Section("keys", tab: "keys");
            s.Bool("on", true, SettingScope.User);
        })));
        Assert.Equal(new[] { "keys", "keys.bindings", "keys.a" }, r.SectionsOf("keys").Select(s => s.Id));
        Assert.Equal(new[] { "m.on" }, r.Sections.Single(s => s.Id == "keys").Items);
        Assert.Equal(OptionsRegistry.Engine, r.Sections.Single(s => s.Id == "keys.bindings").Owner);
        Assert.Empty(r.Problems);
    }

    [Fact]
    public void TheEnginesSectionsNameEveryShownEngineSettingOnce()
    {
        var r = Build(new ModSettings());
        var items = r.Sections.SelectMany(s => s.Items).ToList();
        Assert.Equal(items.Count, items.Distinct().Count());
        foreach (var t in new[] { typeof(RenderSettings), typeof(AudioSettings), typeof(InterfaceSettings), typeof(UpdateSettings) })
            foreach (var s in SettingsSchema.Of(t).Settings)
            {
                var item = $"{t.Name}.{s.Name}";
                // the skipped release is the update box's, not an option
                if (t == typeof(RenderSettings) && EngineOptions.NotShownRender.Contains(s.Name)
                    || t == typeof(UpdateSettings) && s.Name == nameof(UpdateSettings.Skipped))
                    Assert.DoesNotContain(item, items);
                else Assert.Contains(item, items);
            }
        Assert.Equal((typeof(RenderSettings), "Shadows"), EngineOptions.SettingOf("RenderSettings.Shadows") is var (type, s2) ? (type, s2.Name) : default);
        Assert.Null(EngineOptions.SettingOf(EngineOptions.Preset));
    }

    // ── the graphics presets ──

    [Fact]
    public void TheDefaultSettingsAreTheHighestPreset()
    {
        Assert.Equal(GraphicsPresets.Default, GraphicsPresets.Of(new RenderSettings())?.Level);
    }

    [Fact]
    public void EachPresetHoldsItselfOnlyAndAChangeMakesItCustom()
    {
        foreach (var p in GraphicsPresets.All)
        {
            var s = new RenderSettings();
            p.Apply(s);
            Assert.Equal(p.Level, GraphicsPresets.Of(s)?.Level);
            Assert.Single(GraphicsPresets.All, q => q.Holds(s));
            // every value valid
            foreach (var (name, value) in p.Values) Assert.Null(SettingsSchema.Of<RenderSettings>().Find(name)!.Check(value));
        }
        var custom = new RenderSettings { Ssao = true };
        Assert.Null(GraphicsPresets.Of(custom));
        // a look choice is the player's: the preset stays
        Assert.Equal(GraphicsPresets.Default, GraphicsPresets.Of(new RenderSettings
        {
            Sky = SkyStyle.Original, FogCurve = FogCurve.Linear, TerrainOcclusion = GroundOcclusionLevel.Objects, TerrainOcclusionStrength = 2,
        })?.Level);
        Assert.DoesNotContain(GraphicsPresets.All.SelectMany(p => p.Values), v => v.Setting.StartsWith("TerrainOcclusion", StringComparison.Ordinal));
    }

    [Fact]
    public void ThePresetsCarryTheOriginalsValues()
    {
        RenderSettings At(int level)
        {
            var s = new RenderSettings();
            GraphicsPresets.All[level].Apply(s);
            return s;
        }
        // S 00695860: ground detail, shadows from the shadow detail above 1/6, the mirror from its quality above 0
        Assert.Equal(new[] { 0f, 0.25f, 0.5f, 0.75f, 1f }, Enumerable.Range(0, 5).Select(l => At(l).GroundDetail));
        Assert.Equal(new[] { false, false, true, true, true }, Enumerable.Range(0, 5).Select(l => At(l).Shadows));
        Assert.Equal(new[] { 2, 4, 6 }, Enumerable.Range(2, 3).Select(l => At(l).ShadowQuality));
        // the original's 512, 1024, 2048 twice over for the remake's shared cascades
        Assert.Equal(new[] { 1024, 2048, 4096 }, Enumerable.Range(2, 3).Select(l => At(l).ShadowMapSize));
        Assert.Equal(new[] { ReflectionMode.Off, ReflectionMode.Planar, ReflectionMode.Planar, ReflectionMode.Planar, ReflectionMode.Planar },
            Enumerable.Range(0, 5).Select(l => At(l).Reflections));
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, Enumerable.Range(0, 5).Select(l => At(l).ReflectionDetail));
        Assert.Equal(new[] { 0.25f, 0.5f, 0.75f, 1f }, Enumerable.Range(1, 4).Select(l => At(l).MirrorQuality));
        Assert.Equal(new[] { BuildingLodMode.ByDistance, BuildingLodMode.ByDistance, BuildingLodMode.ByDistance, BuildingLodMode.ByDistance, BuildingLodMode.Part0 },
            Enumerable.Range(0, 5).Select(l => At(l).BuildingLod));
        Assert.Equal(new[] { 0f, 0.25f, 0.5f, 0.75f }, Enumerable.Range(0, 4).Select(l => At(l).ObjectDetails));
        // never MSAA (the maintainer, 2026-10-25); FXAA from the second preset; the original's look everywhere
        Assert.All(Enumerable.Range(0, 5).Select(At), s =>
        {
            Assert.Equal(MsaaLevel.Off, s.Msaa);
            Assert.False(s.Ssao || s.Taa || s.DepthOfField);
            Assert.Equal(WaterStyle.Original, s.WaterLook);
            Assert.Equal(TerrainDetail.Low, s.TerrainDetail);
        });
        Assert.Equal(new[] { ScreenSpaceAA.Off, ScreenSpaceAA.Fxaa, ScreenSpaceAA.Fxaa, ScreenSpaceAA.Fxaa, ScreenSpaceAA.Fxaa },
            Enumerable.Range(0, 5).Select(l => At(l).ScreenSpaceAA));
    }

    [Theory]
    // the first start's preset by the adapter's kind (renderer.md §19; the original's fill-rate thresholds S 00695fc0)
    [InlineData(Godot.RenderingDevice.DeviceType.DiscreteGpu, 4)]
    [InlineData(Godot.RenderingDevice.DeviceType.IntegratedGpu, 1)]
    [InlineData(Godot.RenderingDevice.DeviceType.Other, 1)]
    [InlineData(Godot.RenderingDevice.DeviceType.VirtualGpu, 0)]
    [InlineData(Godot.RenderingDevice.DeviceType.Cpu, 0)]
    public void TheFirstStartChoosesThePresetByTheAdapter(Godot.RenderingDevice.DeviceType adapter, int preset) =>
        Assert.Equal(preset, GraphicsPresets.Detected(adapter));

    [Fact]
    public void ASettingsFileWithoutGraphicsIsAFirstStart()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sadk-first-start-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var file = Sadk.Engine.GameFolderSettings.Load(dir);
            Assert.False(file.Holds(typeof(RenderSettings)));
            file.Bind(new RenderSettings());
            Assert.True(file.TrySave());
            Assert.True(Sadk.Engine.GameFolderSettings.Load(dir).Holds(typeof(RenderSettings)));
        }
        finally { Directory.Delete(dir, recursive: true); }
    }
}
