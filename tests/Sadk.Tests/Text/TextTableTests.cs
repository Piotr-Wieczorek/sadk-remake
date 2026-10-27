using System.Text.RegularExpressions;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Text;

/// <summary>
/// The remake's own text tables against the code that uses them (docs/remake/assets.md §8). Each owner (the engine and
/// the shipped mods) keeps its keys under its own prefix in <c>game/language/&lt;lang&gt;/&lt;owner&gt;.txt</c>; every key
/// the code or the XML names is in every shipped language of its owner, every key of a table is used, the languages of an
/// owner hold the same keys, and no table repeats the original's keys (<c>!SETTINGS</c>, <c>!EXIT</c>), which come from
/// the installation's tables.
/// </summary>
public sealed partial class TextTableTests
{
    static readonly (string Prefix, string Tables)[] Owners =
    {
        ("!engine.", "src/Sadk.Presentation/assets/game/language/{0}/engine.txt"),
        ("!core.game.", "src/Base/core.game/assets/game/language/{0}/core.game.txt"),
        ("!core.mainmenu.", "src/Base/core.mainmenu/assets/game/language/{0}/core.mainmenu.txt"),
        ("!tools.assetbrowser.", "src/Mods/Tools.AssetBrowser/assets/game/language/{0}/tools.assetbrowser.txt"),
        ("!tools.mapviewer.", "src/Mods/Tools.MapViewer/assets/game/language/{0}/tools.mapviewer.txt"),
        ("!refined.", "src/Mods/Refined/assets/game/language/{0}/refined.txt"),
    };

    static readonly string[] Languages = { "en", "de" };

    // the code that shows texts: the engine, the game, the shipped mods (not the testbed viewer)
    static readonly string[] SourceFolders = { "src/Sadk.Engine", "src/Sadk.Presentation", "src/Sadk.Game", "src/Sadk.Simulation", "src/Sadk.Client", "src/Sadk.MainMenu", "src/Base", "src/Mods" };

    [GeneratedRegex("\"(![a-z][a-z.]*\\.[A-Za-z0-9_.]+)\"")]
    private static partial Regex Literal();

    [GeneratedRegex("\\$\"(![a-z][a-z.]*\\.[A-Za-z0-9_.]*)\\{")]
    private static partial Regex InterpolatedPrefix();

    // an input action's name ("core.game.pause", the start of $"core.game.action{button}"), whose label is !<name>
    [GeneratedRegex("\\$?\"((?:engine|core\\.[a-z]+)\\.[a-z][a-z0-9_.]*)[\"{]")]
    private static partial Regex ActionName();

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();

    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Sadk.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("no Sadk.sln above the tests");
        return root;
    }

    static Dictionary<string, HashSet<string>> Table(string root, string tables) =>
        Languages.ToDictionary(l => l, l => File.ReadAllLines(Path.Combine(root, string.Format(tables, l)))
            .Where(line => line.StartsWith('!')).Select(line => line.Split('\t')[0]).ToHashSet(StringComparer.Ordinal));

    /// <summary>
    /// The keys the sources name: string literals, and the fixed starts of interpolated keys (<c>$"!engine.mods.ModOrigin.{origin}"</c>).
    /// Comments do not count.
    /// </summary>
    static (HashSet<string> Literals, HashSet<string> Prefixes) Used(string root) => Used(root, new HashSet<string>(StringComparer.Ordinal));

    /// <summary>
    /// The keys the sources name, and in <paramref name="actions"/> the labels of the input actions they name (the options panel's
    /// key bindings show <c>!&lt;action&gt;</c>).
    /// </summary>
    static (HashSet<string> Literals, HashSet<string> Prefixes) Used(string root, HashSet<string> actions)
    {
        var literals = new HashSet<string>(StringComparer.Ordinal);
        var prefixes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var folder in SourceFolders)
            foreach (var file in Directory.EnumerateFiles(Path.Combine(root, folder), "*.*", SearchOption.AllDirectories))
            {
                var rel = file.Replace('\\', '/');
                if (rel.Contains("/obj/") || rel.Contains("/bin/") || rel.Contains("/release/") || rel.Contains("/.godot/")) continue;
                string text;
                if (file.EndsWith(".cs", StringComparison.Ordinal))
                    text = string.Join("\n", File.ReadLines(file).Where(l => !l.TrimStart().StartsWith("//", StringComparison.Ordinal)));
                else if (file.EndsWith(".xml", StringComparison.Ordinal))
                    text = XmlComment().Replace(File.ReadAllText(file), "");
                else continue;
                foreach (Match m in Literal().Matches(text)) literals.Add(m.Groups[1].Value);
                foreach (Match m in InterpolatedPrefix().Matches(text)) prefixes.Add(m.Groups[1].Value);
                if (file.EndsWith(".cs", StringComparison.Ordinal))
                    foreach (Match m in ActionName().Matches(text))
                        if (m.Value.EndsWith('{')) prefixes.Add("!" + m.Groups[1].Value);
                        else actions.Add("!" + m.Groups[1].Value);
            }
        return (literals, prefixes);
    }

    /// <summary>
    /// The keys the options screen builds from the settings' declarations: labels, headings, enum values, choices, and the
    /// labels of the shipped mods' settings.
    /// </summary>
    static HashSet<string> SettingKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in new[] { typeof(RenderSettings), typeof(WindowSettings), typeof(InterfaceSettings), typeof(AudioSettings), typeof(NetworkSettings) })
        {
            var schema = SettingsSchema.Of(t);
            foreach (var s in schema.Settings)
            {
                keys.Add(s.TextKey);
                keys.Add(s.HeadingKey);
                if (s.Type.IsEnum) keys.UnionWith(Enum.GetValues(s.Type).Cast<object>().Select(s.ValueKey));
                if (s.Choices is { } choices) keys.UnionWith(choices.Select(s.ChoiceKey));
            }
        }
        // the mods' declared settings the options panel lists: !<name> and !<name>.<choice> (core.game's, refined's)
        var mods = new ModSettings();
        mods.Declare("core.game", new Core.Game.Rendering.CoreGameSettings());
        mods.Declare("refined", new global::Refined.RefinedSettings());
        foreach (var d in mods.Declarations)
        {
            keys.Add("!" + d.Name);
            if (d.Choices is { } c) keys.UnionWith(c.Select(x => $"!{d.Name}.{x}"));
        }
        return keys;
    }

    /// <summary>
    /// Every setting of a shipped mod has its label in every language of the mod's table.
    /// </summary>
    [Fact]
    public void EveryShippedModSettingHasItsLabel()
    {
        var root = Root();
        var mods = new ModSettings();
        mods.Declare("refined", new global::Refined.RefinedSettings());
        var table = Table(root, Owners.Single(o => o.Prefix == "!refined.").Tables);
        foreach (var d in mods.Declarations)
            foreach (var lang in Languages)
                Assert.Contains("!" + d.Name, table[lang]);
    }

    [Fact]
    public void EveryKeyTheCodeNamesIsInEveryLanguageOfItsOwner()
    {
        var root = Root();
        var (literals, _) = Used(root);
        // a settings section's text prefix starts its keys and is no key itself
        literals.ExceptWith(new[] { typeof(RenderSettings), typeof(WindowSettings), typeof(InputSettings), typeof(InterfaceSettings), typeof(AudioSettings),
                                    typeof(NetworkSettings) }
            .Select(t => t.GetCustomAttributes(typeof(SettingsSectionAttribute), false).Cast<SettingsSectionAttribute>().Single().TextPrefix));
        // keys built from values: one per value
        var built = Enum.GetNames<ModOrigin>().Select(o => $"!engine.mods.ModOrigin.{o}");
        var missing = new List<string>();
        foreach (var (prefix, tables) in Owners)
        {
            var table = Table(root, tables);
            foreach (var key in literals.Concat(built).Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
                foreach (var lang in Languages)
                    if (!table[lang].Contains(key)) missing.Add($"{lang}: {key}");
        }
        Assert.Empty(missing);
    }

    [Fact]
    public void EveryKeyOfATableIsUsed()
    {
        var root = Root();
        var actions = new HashSet<string>(StringComparer.Ordinal);
        var (literals, prefixes) = Used(root, actions);
        var settings = SettingKeys();
        settings.UnionWith(actions);
        bool IsUsed(string key) =>
            literals.Contains(key) || settings.Contains(key) || prefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal))
            || key.EndsWith(".tip", StringComparison.Ordinal) && IsUsedBase(key[..^4]);
        bool IsUsedBase(string key) =>
            literals.Contains(key) || settings.Contains(key) || prefixes.Any(p => key.StartsWith(p, StringComparison.Ordinal));
        var unused = Owners.SelectMany(o => Table(root, o.Tables)["en"]).Where(k => !IsUsed(k)).ToList();
        Assert.Empty(unused);
    }

    [Fact]
    public void AnOwnersLanguagesHoldTheSameKeysUnderItsPrefix()
    {
        var root = Root();
        foreach (var (prefix, tables) in Owners)
        {
            var table = Table(root, tables);
            Assert.Empty(table["en"].Except(table["de"]).Select(k => $"only en: {k}"));
            Assert.Empty(table["de"].Except(table["en"]).Select(k => $"only de: {k}"));
            // the original's keys come from the installation's tables, never from ours
            Assert.DoesNotContain(table["en"], k => !k.StartsWith(prefix, StringComparison.Ordinal));
        }
    }
}
