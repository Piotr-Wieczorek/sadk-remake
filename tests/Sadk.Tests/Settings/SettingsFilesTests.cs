using System.Reflection;
using Sadk.Engine;
using System.Runtime.Loader;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The two files settings are kept in, byte for byte: the game folder's <c>settings.xml</c> with every engine section's setting
/// away from its default, and a mod profile with a value of every setting the base game and the shipped mods with settings
/// declare. Each is written, read and written again to the same bytes, and the bytes (length and SHA-256, with the line ends
/// as LF: the files have the system's, CRLF on Windows) are the kept file <c>Settings/files.txt</c>: a change of how settings
/// are declared or checked leaves both files as they are. Run with <c>SADK_SETTINGS_FILES=&lt;file&gt;</c> it writes the lines
/// to that file.
/// </summary>
public sealed class SettingsFilesTests : IDisposable
{
    static readonly (string Id, string Assembly)[] Mods =
    {
        ("archery", "ArcheryMod"), ("builderprofession", "BuilderProfession"), ("fleet", "FleetMod"), ("highestfirst", "HighestFirstMod"),
        ("hill", "HillMod"), ("navalcombatfix", "NavalCombatFix"),
    };

    readonly string dir = Path.Combine(Path.GetTempPath(), "sadk-settings-files-" + Guid.NewGuid().ToString("N"));

    public SettingsFilesTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    // the bytes with LF line ends: the files are written with the system's (XDocument.Save, Environment.NewLine), CRLF on Windows
    // as every release wrote them there, LF elsewhere; the kept hashes are of the LF form
    static string Hash(byte[] bytes)
    {
        var lf = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n"));
        return $"{lf.Length} {System.Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(lf))}";
    }

    // a valid value other than the default: the other bool, the next enum value or choice, the other end of the range
    static object Changed(Type type, object @default, double min, double max, IReadOnlyList<string>? choices)
    {
        if (type == typeof(bool)) return !(bool)@default;
        if (type.IsEnum)
        {
            var values = Enum.GetValues(type);
            return values.GetValue((Array.IndexOf(values, @default) + 1) % values.Length)!;
        }
        if (type == typeof(string))
            return choices is { Count: > 1 } c ? c[(c.ToList().IndexOf((string)@default) + 1) % c.Count] : "changed";
        double d = System.Convert.ToDouble(@default, System.Globalization.CultureInfo.InvariantCulture);
        double v = !double.IsNaN(min) && !double.IsNaN(max) ? (d == max ? min : max) : d + 1;
        return SettingValue.FromNumber(type, v);
    }

    static object Changed(SettingInfo s)
    {
        if (s.Choices is { Length: > 1 } c && double.IsNaN(s.Min) && double.IsNaN(s.Max))
            return s.FromNumber(c.First(x => x != System.Convert.ToInt32(s.Default)));
        return Changed(s.Type, s.Default, s.Min, s.Max, null);
    }

    static SettingsSection[] Sections() =>
        EngineOptions.Sections.Entries.Select(e => e.Type).Append(typeof(InputSettings)).Select(t => (SettingsSection)Activator.CreateInstance(t)!).ToArray();

    string SettingsFile()
    {
        var file = GameFolderSettings.Load(dir);
        var sections = Sections();
        foreach (var section in sections)
        {
            file.Bind(section);
            foreach (var s in SettingsSchema.Of(section.GetType()).Settings) s.Set(section, Changed(s));
        }
        file.Language = "de";
        file.InstallationPath = "~/games/sadk";
        Assert.True(file.TrySave());
        var path = Path.Combine(dir, GameFolderSettings.FileName);
        var first = File.ReadAllBytes(path);

        var again = GameFolderSettings.Load(dir);
        foreach (var section in Sections()) again.Bind(section);
        Assert.Empty(again.Problems);
        Assert.True(again.TrySave());
        Assert.Equal(first, File.ReadAllBytes(path));
        return "settings.xml " + Hash(first);
    }

    // the mod's settings as its load declares them
    static void Declare(ModSettings settings, string id, Assembly code) => settings.DeclareMod(id, new[] { code });

    string ProfileFile()
    {
        var context = new AssemblyLoadContext("settings-files", isCollectible: true);
        try
        {
            var settings = new ModSettings();
            settings.DeclareMod("core.mainmenu", new[] { typeof(Core.MainMenu.MainMenuSettings) });
            Core.Game.Rendering.CoreGameSettings.DeclareAll(settings);
            Core.MapEditor.EditorSettings.DeclareAll(settings);
            foreach (var (id, name) in Mods)
            {
                var built = Path.Combine(AppContext.BaseDirectory, "testmods", name, "bin", name + ".dll");
                Declare(settings, id, context.LoadFromAssemblyPath(File.Exists(built) ? built : Path.Combine(AppContext.BaseDirectory, name + ".dll")));
            }
            var profiles = Path.Combine(dir, "profiles");
            var profile = ModProfile.Load(profiles);
            foreach (var d in settings.Declarations.OrderBy(d => d.Name, StringComparer.Ordinal))
                profile.SetSettingValue(d.Name, SettingValue.Format(Changed(d.Type, d.Default, d.Min, d.Max, d.Choices)));
            Assert.True(profile.TrySave());
            var path = Directory.GetFiles(profiles, "*", SearchOption.AllDirectories).Single();
            var first = File.ReadAllBytes(path);

            var again = ModProfile.Load(profiles);
            settings.SetValues(again.SettingValues);
            Assert.All(settings.Declarations, d => Assert.NotEqual(SettingValue.Format(d.Default), SettingValue.Format(d.Scope == SettingScope.Match ? settings.MatchDefault(d.Name) : settings.Value(d.Name))));
            Assert.True(again.TrySave());
            Assert.Equal(first, File.ReadAllBytes(path));
            return "profile " + Hash(first);
        }
        finally { context.Unload(); }
    }

    [Fact]
    public void BothFilesKeepTheirBytes()
    {
        var lines = new[] { SettingsFile(), ProfileFile() };
        if (Environment.GetEnvironmentVariable("SADK_SETTINGS_FILES") is { Length: > 0 } target)
            File.WriteAllLines(target, lines);
        var kept = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Settings", "files.txt"));
        Assert.Equal(kept, lines);
    }
}
