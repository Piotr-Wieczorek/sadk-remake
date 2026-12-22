using System.Xml.Linq;
using Sadk.Engine;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The game folder's <c>settings.xml</c> with the sections the game binds (docs/remake/assets.md §3): defaults for what the
/// file lacks, a round trip of every value, what the file has that this version does not know kept, wrong values
/// reported and defaulted; every setting has its texts in the engine's tables; the mods' user settings change at run time
/// and are kept in the profile. What a save keeps of a section (the chosen settings alone): <see cref="SettingsChoiceTests"/>.
/// </summary>
public sealed class SettingsTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "sadk-settings-" + Guid.NewGuid().ToString("N"));

    public SettingsTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string File(string xml)
    {
        System.IO.File.WriteAllText(Path.Combine(dir, GameFolderSettings.FileName), xml);
        return dir;
    }

    static IEnumerable<(string Name, object Value)> Values(SettingsSection s) =>
        SettingsSchema.Of(s.GetType()).Settings.Select(i => (i.Name, i.Get(s)));

    [Fact]
    public void WithoutAFileEverySettingHasItsDefault()
    {
        var file = GameFolderSettings.Load(dir);
        var graphics = new RenderSettings();
        var window = new WindowSettings();
        file.Bind(graphics);
        file.Bind(window);
        Assert.Empty(file.Problems);
        Assert.Equal(Values(new RenderSettings()), Values(graphics));
        Assert.Equal(Values(new WindowSettings()), Values(window));
        Assert.Equal(ReflectionMode.Planar, graphics.Reflections);
        Assert.Equal(4096, graphics.ShadowMapSize);
        Assert.Equal(WindowMode.Windowed, window.Mode);
    }

    [Fact]
    public void EveryValueGoesThroughTheFileAndBack()
    {
        var file = GameFolderSettings.Load(dir);
        var graphics = new RenderSettings();
        var window = new WindowSettings();
        file.Bind(graphics);
        file.Bind(window);
        file.Language = "en";
        file.InstallationPath = "/games/sadk";
        // every setting away from its default: the next enum value, a number within its range, the other bool
        foreach (var section in new SettingsSection[] { graphics, window })
            foreach (var s in SettingsSchema.Of(section.GetType()).Settings)
                s.Set(section, Changed(s));
        Assert.True(file.TrySave());

        var again = GameFolderSettings.Load(dir);
        var graphics2 = new RenderSettings();
        var window2 = new WindowSettings();
        again.Bind(graphics2);
        again.Bind(window2);
        Assert.Empty(again.Problems);
        Assert.Equal(Values(graphics), Values(graphics2));
        Assert.Equal(Values(window), Values(window2));
        Assert.NotEqual(Values(new RenderSettings()), Values(graphics2));
        Assert.Equal("en", again.Language);
        Assert.Equal("/games/sadk", again.InstallationPath);
    }

    static object Changed(SettingInfo s)
    {
        if (s.Type == typeof(bool)) return !(bool)s.Default;
        if (s.Type.IsEnum)
        {
            var values = Enum.GetValues(s.Type);
            return values.GetValue((Array.IndexOf(values, s.Default) + 1) % values.Length)!;
        }
        if (s.Type == typeof(string)) return "changed";
        double v = s.Choices is { Length: > 1 } c ? c.First(x => x != System.Convert.ToInt32(s.Default))
                 : s.HasRange ? (System.Convert.ToDouble(s.Default) == s.Max ? s.Min : s.Max)
                 : System.Convert.ToDouble(s.Default) + 1;
        return s.FromNumber(v);
    }

    [Fact]
    public void WhatThisVersionDoesNotKnowIsKept()
    {
        File("""
            <Settings>
              <Future option="1"/>
              <Graphics extra="x">
                <Reflections mode="Off" foo="bar"/>
                <NewThing a="b"/>
              </Graphics>
            </Settings>
            """);
        var file = GameFolderSettings.Load(dir);
        var graphics = new RenderSettings();
        file.Bind(graphics);
        Assert.Equal(ReflectionMode.Off, graphics.Reflections);
        graphics.Shadows = false;
        Assert.True(file.TrySave());

        var root = XDocument.Load(Path.Combine(dir, GameFolderSettings.FileName)).Root!;
        Assert.Equal("1", (string?)root.Element("Future")?.Attribute("option"));
        var g = root.Element("Graphics")!;
        Assert.Equal("x", (string?)g.Attribute("extra"));
        Assert.Equal("b", (string?)g.Element("NewThing")?.Attribute("a"));
        Assert.Equal("bar", (string?)g.Element("Reflections")?.Attribute("foo"));
        Assert.Equal("Off", (string?)g.Element("Reflections")?.Attribute("mode"));
        Assert.Equal("false", (string?)g.Element("Shadows")?.Attribute("enabled"));
        // only the chosen settings are written (the file's and the changed one); an untouched one follows its default
        foreach (var s in SettingsSchema.Of<RenderSettings>().Settings.Where(s => s.Name is not (nameof(RenderSettings.Reflections) or nameof(RenderSettings.Shadows))))
            Assert.Null((s.Element.Length == 0 ? g : g.Element(s.Element))?.Attribute(s.Attribute));
    }

    [Fact]
    public void WrongValuesAreReportedAndGetTheirDefaults()
    {
        File("""
            <Settings>
              <Window mode="Fullscreen" vsync="sometimes" maxFps="75" width="100"/>
              <Graphics>
                <Reflections mode="Mirror" strength="abc" rate="7" objects="yes" range="2000"/>
                <Fog mode="2"/>
                <Shadows mapSize="3000" range="-1" darkness="0.5"/>
                <Textures anisotropy="16"/>
              </Graphics>
            </Settings>
            """);
        var file = GameFolderSettings.Load(dir);
        var graphics = new RenderSettings { Reflections = ReflectionMode.Off, ReflectionStrength = 2, ShadowMapSize = 8192 };
        var window = new WindowSettings();
        file.Bind(graphics);
        file.Bind(window);
        // wrong: the reflection mode, strength, rate and objects, the fog given as a number, the shadow map's size and
        // range, V-Sync, the window's width
        Assert.Equal(9, file.Problems.Count);
        Assert.Contains(file.Problems, p => p.Contains("<Graphics><Reflections mode>") && p.Contains("Mirror") && p.Contains("Planar"));
        Assert.Contains(file.Problems, p => p.Contains("<Graphics><Shadows mapSize>") && p.Contains("not one of 512, 1024, 2048, 4096, 8192, 16384"));
        Assert.Contains(file.Problems, p => p.Contains("<Window width>") && p.Contains("below 320"));
        Assert.Equal(ReflectionMode.Planar, graphics.Reflections);
        Assert.Equal(1f, graphics.ReflectionStrength);
        Assert.Equal(1, graphics.ReflectionRate);
        Assert.True(graphics.ReflectObjects);
        Assert.Equal(FogMode.Dynamic, graphics.Fog);
        Assert.Equal(4096, graphics.ShadowMapSize);
        Assert.Equal(2.5f, graphics.ShadowRange);
        Assert.Equal(1600, window.Width);
        Assert.Equal(VSync.On, window.VSync);
        // the right ones are taken, a number in range but not listed included
        Assert.Equal(2000f, graphics.ReflectionRange);
        Assert.Equal(0.5f, graphics.ShadowDarkness);
        Assert.Equal(16, graphics.Anisotropy);
        Assert.Equal(WindowMode.Fullscreen, window.Mode);
        Assert.Equal(75, window.MaxFps);
    }

    [Fact]
    public void AFileThatIsNoXmlStartsEmptyAndIsKeptAside()
    {
        File("<Settings><Graphics>");
        var file = GameFolderSettings.Load(dir);
        file.Bind(new RenderSettings());
        Assert.Null(file.InstallationPath);
        Assert.True(System.IO.File.Exists(Path.Combine(dir, GameFolderSettings.FileName + ".bad")));
    }

    [Fact]
    public void RelocatedSettingsKeepEverything()
    {
        var file = GameFolderSettings.Load(dir);
        var graphics = new RenderSettings { Sky = SkyStyle.Original };
        file.Bind(graphics);
        file.ConversionFolder = "/converted";
        file.Language = "de";
        var other = Path.Combine(dir, "user");
        file.Relocate(other);
        Assert.True(file.TrySave());
        var moved = GameFolderSettings.Load(other);
        var g = new RenderSettings();
        moved.Bind(g);
        Assert.Equal(SkyStyle.Original, g.Sky);
        Assert.Equal("/converted", moved.ConversionFolder);
        Assert.Equal("de", moved.Language);
    }

    [Fact]
    public void SettingsHaveDistinctPlacesInTheFile()
    {
        foreach (var t in new[] { typeof(RenderSettings), typeof(WindowSettings), typeof(InterfaceSettings) })
        {
            var schema = SettingsSchema.Of(t);
            Assert.Equal(schema.Settings.Count, schema.Settings.Select(s => (s.Element, s.Attribute)).Distinct().Count());
            foreach (var s in schema.Settings)
            {
                Assert.Null(s.Check(s.Default));
                if (s.Choices is { Length: > 0 } c && !s.HasRange) Assert.Contains(System.Convert.ToInt32(s.Default), c);
            }
        }
    }

    /// <summary>
    /// The options screen shows keys: every label, every heading of an element with several settings, every enum value
    /// and the screen's own texts are in the engine's English and German tables.
    /// </summary>
    [Fact]
    public void EverySettingHasItsTextsInTheEnginesTables()
    {
        var root = AppContext.BaseDirectory;
        while (!System.IO.File.Exists(Path.Combine(root, "Sadk.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("no Sadk.sln above the tests");
        foreach (var lang in new[] { "en", "de" })
        {
            var keys = System.IO.File.ReadAllLines(Path.Combine(root, "src/Sadk.Presentation/assets/game/language", lang, "engine.txt"))
                .Where(l => l.StartsWith('!')).Select(l => l.Split('\t')[0]).ToHashSet();
            var missing = new List<string>();
            foreach (var t in new[] { typeof(RenderSettings), typeof(WindowSettings), typeof(InterfaceSettings) })
            {
                var schema = SettingsSchema.Of(t);
                foreach (var s in schema.Settings)
                {
                    // the window's size and screen have rows of the options screen's own
                    if (t == typeof(WindowSettings) && s.Name is nameof(WindowSettings.Width) or nameof(WindowSettings.Height) or nameof(WindowSettings.Screen))
                        continue;
                    missing.Add(s.TextKey);
                    if (s.Element.Length > 0 && schema.Settings.Count(o => o.Element == s.Element) > 1) missing.Add(s.HeadingKey);
                    if (s.Type.IsEnum) missing.AddRange(Enum.GetValues(s.Type).Cast<object>().Select(s.ValueKey));
                }
            }
            missing.AddRange(new[] { "!engine.options", "!engine.options.back", "!engine.options.defaults", "!engine.language.name",
                "!engine.window.resolution", "!engine.window.screen", "!engine.window.screen.auto", "!engine.options.preset",
                GraphicsPresets.CustomKey });
            missing.AddRange(GraphicsPresets.All.Select(p => p.TitleKey));
            // the engine's tabs' and sections' titles (the original's, such as !VIDEO, are the original's tables')
            var options = EngineOptions.Build(null, new[] { "engine.camera.forward" });
            missing.AddRange(options.Tabs.Select(t => t.TitleKey).Concat(options.Sections.Select(s => s.TitleKey))
                .Where(k => k.StartsWith("!engine.", StringComparison.Ordinal)));
            Assert.Empty(missing.Distinct().Where(k => !keys.Contains(k)).Select(k => $"{lang}: {k}"));
        }
    }

    [Fact]
    public void UserSettingsChangeWhileTheModsRunAndAreKeptInTheProfile()
    {
        var settings = new ModSettings();
        settings.Bool("mymod.foam", true, SettingScope.User);
        settings.Float("mymod.speed", 1.5f, SettingScope.User);
        settings.Int("mymod.strength", 3, SettingScope.Startup);
        string? changed = null;
        settings.Changed += n => changed = n;
        settings.Set("mymod.speed", 2.25f);
        Assert.Equal("mymod.speed", changed);
        Assert.Equal(2.25f, settings.Get<float>("mymod.speed"));
        Assert.Throws<InvalidOperationException>(() => settings.Set("mymod.strength", 4));
        Assert.Throws<ArgumentException>(() => settings.Set("mymod.foam", 1));
        Assert.Equal(new[] { "mymod.foam", "mymod.speed" }, settings.OfScope(SettingScope.User).Select(d => d.Name));

        var profile = ModProfile.Load(dir);
        profile.SetSettingValue("mymod.speed", SettingValue.Format(2.25f));
        profile.SetSettingValue("mymod.foam", "false");
        profile.SetSettingValue("mymod.foam", null);
        Assert.True(profile.TrySave());
        var again = ModProfile.Load(dir);
        Assert.Equal(new[] { ("mymod.speed", "2.25") }, again.SettingValues);
        var fresh = new ModSettings();
        fresh.Float("mymod.speed", 1.5f, SettingScope.User);
        fresh.SetValues(again.SettingValues);
        Assert.Equal(2.25f, fresh.Get<float>("mymod.speed"));
    }
}
