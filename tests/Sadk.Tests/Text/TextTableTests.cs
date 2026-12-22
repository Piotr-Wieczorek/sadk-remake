using System.Runtime.Loader;
using System.Text.RegularExpressions;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Text;

/// <summary>
/// The remake's own text tables against the code that uses them (docs/remake/assets.md §8). Each owner (the engine and
/// the shipped mods) keeps its keys under its own prefix in <c>game/language/&lt;lang&gt;/&lt;owner&gt;.txt</c>; every key
/// the code or the XML names, and every label of a shipped mod's settings, is in every shipped language of its owner,
/// every key of a table is used, the languages of an owner hold the same keys, and no table repeats the original's keys
/// (<c>!SETTINGS</c>, <c>!EXIT</c>), which come from the installation's tables.
/// </summary>
public sealed partial class TextTableTests
{
    /// <summary>
    /// The shipped gameplay mods with a table of their own
    /// (<c>src/Mods/&lt;folder&gt;/assets/game/language/&lt;lang&gt;/&lt;id&gt;.txt</c>: <c>!&lt;id&gt;</c>, the heading of its
    /// options section, and <c>!&lt;id&gt;.&lt;name&gt;</c>) and the simulation assembly whose settings stages declare the
    /// settings the options panel labels from it (as the tests build it, in <c>testmods/&lt;assembly&gt;/bin</c>; null for a
    /// mod without one).
    /// </summary>
    static readonly (string Id, string Folder, string? Assembly)[] Mods =
    {
        ("alchemy", "Alchemy", "AlchemyMod"),
        ("archery", "Archery", "ArcheryMod"),
        ("firstperson", "FirstPerson", null),
        ("fleet", "Fleet", "FleetMod"),
        ("garrisonslots", "GarrisonSlots", "GarrisonSlotsMod"),
        ("highestfirst", "HighestFirst", "HighestFirstMod"),
        ("hill", "Hill", "HillMod"),
        ("humanwave", "HumanWave", "HumanWaveMod"),
    };

    static readonly (string Prefix, string Tables)[] Owners =
    [
        ("!engine.", "src/Sadk.Presentation/assets/game/language/{0}/engine.txt"),
        ("!core.game.", "src/Base/core.game/assets/game/language/{0}/core.game.txt"),
        ("!core.mainmenu.", "src/Base/core.mainmenu/assets/game/language/{0}/core.mainmenu.txt"),
        ("!tools.assetbrowser.", "src/Mods/Tools.AssetBrowser/assets/game/language/{0}/tools.assetbrowser.txt"),
        .. Mods.Select(m => ("!" + m.Id, $"src/Mods/{m.Folder}/assets/game/language/{{0}}/{m.Id}.txt")),
    ];

    static readonly string[] Languages = { "en", "de" };

    // the code that shows texts: the engine, the game, the shipped mods (not the testbed viewer)
    static readonly string[] SourceFolders = { "src/Sadk.Engine", "src/Sadk.Presentation", "src/Sadk.Game", "src/Sadk.Simulation", "src/Sadk.Session", "src/Sadk.Client", "src/Sadk.MainMenu", "src/Base", "src/Mods" };

    [GeneratedRegex("\"(![a-z][a-z.]*\\.[A-Za-z0-9_.]+)\"")]
    private static partial Regex Literal();

    [GeneratedRegex("\\$\"(![a-z][a-z.]*\\.[A-Za-z0-9_.]*)\\{")]
    private static partial Regex InterpolatedPrefix();

    // an input action's name ("core.game.pause", the start of $"core.game.action{button}"; a shipped mod's "firstperson.toggle",
    // "fleet.dock"), whose label is !<name>
    static readonly Regex ActionName = new(
        $"\\$?\"((?:engine|core\\.[a-z]+|{string.Join('|', Mods.Select(m => Regex.Escape(m.Id)))})\\.[a-z][a-z0-9_.]*)[\"{{]",
        RegexOptions.CultureInvariant);

    [GeneratedRegex("<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex XmlComment();

    static string Root()
    {
        var root = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(root, "Sadk.sln"))) root = Path.GetDirectoryName(root) ?? throw new InvalidOperationException("no Sadk.sln above the tests");
        return root;
    }

    static Dictionary<string, HashSet<string>> Table(string root, string tables) =>
        Languages.ToDictionary(l => l, l => Keys(root, tables, l).Where(k => k.StartsWith('!')).ToHashSet(StringComparer.Ordinal));

    // every key of a table: the ones the code names (!…) and the ones definitions name (a sacrifice's or a building's Name)
    static HashSet<string> Keys(string root, string tables, string language) =>
        File.ReadAllLines(Path.Combine(root, string.Format(tables, language)))
            .Where(line => line.Length > 0 && !line.StartsWith("//", StringComparison.Ordinal)).Select(line => line.Split('\t')[0])
            .ToHashSet(StringComparer.Ordinal);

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
                    foreach (Match m in ActionName.Matches(text))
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
        foreach (var t in new[] { typeof(RenderSettings), typeof(WindowSettings), typeof(InterfaceSettings), typeof(AudioSettings), typeof(NetworkSettings),
                                  typeof(UpdateSettings) })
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
        // the mods' declared settings the options panel and the set-ups' slot column list: !<name> and !<name>.<choice>, a
        // setting of a registry kind's entries its default's !<name>.default (core.game's, its client's and its simulation's)
        var mods = new ModSettings();
        Core.Game.Rendering.CoreGameSettings.DeclareAll(mods);
        mods.DeclareMod("core.game", new[] { typeof(Core.Game.PlayerTable).Assembly });
        foreach (var d in mods.Declarations)
        {
            keys.Add("!" + d.Name);
            if (d.Choices is { } c) keys.UnionWith(c.Select(x => $"!{d.Name}.{x}"));
            if (d.Entries is not null) keys.Add($"!{d.Name}.default");
        }
        keys.UnionWith(ModSettingKeys());
        return keys;
    }

    /// <summary>
    /// The keys the options panel shows for the settings of the shipped mods in <see cref="Mods"/>: each setting's label
    /// (<c>!&lt;id&gt;.&lt;name&gt;</c>), its choices' labels, and the heading of a section titled by a key. Each must be in its
    /// mod's table.
    /// </summary>
    static HashSet<string> ModSettingKeys()
    {
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var context = new AssemblyLoadContext("text-tables", isCollectible: true);
        try
        {
            var settings = new ModSettings();
            foreach (var (id, _, name) in Mods)
            {
                if (name is null) continue;
                var code = context.LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", name, "bin", name + ".dll"));
                settings.DeclareMod(id, new[] { code });
            }
            foreach (var d in settings.Declarations)
            {
                keys.Add("!" + d.Name);
                if (d.Choices is { } c) keys.UnionWith(c.Select(x => $"!{d.Name}.{x}"));
            }
            keys.UnionWith(settings.Sections.Select(s => s.TitleKey).OfType<string>().Where(k => k.StartsWith('!')));
        }
        finally { context.Unload(); }
        return keys;
    }

    [Fact]
    public void EveryKeyTheCodeNamesIsInEveryLanguageOfItsOwner()
    {
        var root = Root();
        var (literals, _) = Used(root);
        // a settings section's text prefix starts its keys and is no key itself
        literals.ExceptWith(new[] { typeof(RenderSettings), typeof(WindowSettings), typeof(InputSettings), typeof(InterfaceSettings), typeof(AudioSettings),
                                    typeof(NetworkSettings), typeof(UpdateSettings) }
            .Select(t => t.GetCustomAttributes(typeof(SettingsSectionAttribute), false).Cast<SettingsSectionAttribute>().Single().TextPrefix));
        // keys built from values: one per value
        var built = Enum.GetNames<ModOrigin>().Select(o => $"!engine.mods.ModOrigin.{o}").Concat(Enum.GetValues<LeftOutReason>().Select(LeftOutMod.TextKey))
            .Concat(Enum.GetNames<Sadk.Convert.DifferenceKind>().Select(k => $"!engine.differences.{k}"));
        // and the shipped mods' setting labels and section headings, which the options panel shows
        var named = literals.Concat(built).Concat(ModSettingKeys()).ToList();
        var missing = new List<string>();
        foreach (var (prefix, tables) in Owners)
        {
            var table = Table(root, tables);
            foreach (var key in named.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)))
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
            // every key, the ones the definitions name too
            var en = Keys(root, tables, "en");
            var de = Keys(root, tables, "de");
            Assert.Empty(en.Except(de).Select(k => $"{tables}: only en: {k}"));
            Assert.Empty(de.Except(en).Select(k => $"{tables}: only de: {k}"));
            // the original's keys come from the installation's tables, never from ours
            Assert.DoesNotContain(Table(root, tables)["en"], k => !k.StartsWith(prefix, StringComparison.Ordinal));
        }
    }
}
