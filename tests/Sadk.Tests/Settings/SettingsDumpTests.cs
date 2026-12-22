using System.Globalization;
using System.Runtime.Loader;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The dump of every setting the game declares (mods.md §6.2; mod-api.md §7): the engine's sections with each setting's element,
/// attribute, type, default, bounds, step, choices and label; every declaring mod's settings (the base game's built-in mods and
/// the shipped mods) with scope, type, default, bounds, choices and description (a slot setting's registry kind and its being a
/// computer's where it has them), and the places they show in; and the options
/// plan of the base game (tabs, sections, rows), equal to the kept file <c>Settings/settings.txt</c>. A change of a declaration
/// shows here as a difference. Run with <c>SADK_SETTINGS_DUMP=&lt;file&gt;</c> it writes the dump to that file (copy it over the
/// kept one when the change is meant).
/// </summary>
public sealed class SettingsDumpTests
{
    /// <summary>
    /// The shipped mods whose code declares settings, by id and assembly: as the tests build them (<c>testmods/&lt;name&gt;/bin</c>),
    /// else beside the tests.
    /// </summary>
    static readonly (string Id, string Assembly)[] ShippedMods =
    {
        ("archery", "ArcheryMod"), ("builderprofession", "BuilderProfession"), ("fleet", "FleetMod"), ("highestfirst", "HighestFirstMod"),
        ("hill", "HillMod"), ("navalcombatfix", "NavalCombatFix"),
    };

    static string F(object? v) => v switch
    {
        null => "-",
        double d when double.IsNaN(d) => "-",
        IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
        _ => v.ToString() ?? "-",
    };

    /// <summary>
    /// The base game's settings: what the built-in mods' code declares by attribute, as the mod set declares it (their whole
    /// assemblies: core.game's simulation and client, core.mainmenu's, core.mapeditor's), in their load order.
    /// </summary>
    static ModSettings BaseGame()
    {
        var mods = new ModSettings();
        foreach (var (id, title) in new[] { ("core.mainmenu", "Main menu"), ("core.game", "The Settlers: Rise of Cultures"), ("core.mapeditor", "Map editor") })
            mods.SetTitle(id, title);
        mods.DeclareMod("core.mainmenu", new[] { typeof(Core.MainMenu.MainMenuSettings).Assembly });
        mods.DeclareMod("core.game", new[] { typeof(Core.Game.PlayerTable).Assembly, typeof(Core.Game.Rendering.CoreGameSettings).Assembly });
        mods.DeclareMod("core.mapeditor", new[] { typeof(Core.MapEditor.EditorSettings).Assembly });
        return mods;
    }

    static void DumpMods(ModSettings mods, List<string> lines)
    {
        foreach (var d in mods.Declarations.OrderBy(d => d.Name, StringComparer.Ordinal))
            lines.Add($"{d.Name} owner={d.Owner} scope={d.Scope} type={d.Type.Name} default={SettingValue.Format(d.Default)} min={F(d.Min)} max={F(d.Max)} "
                      + $"choices={(d.Choices is { } c ? string.Join("|", c) : "-")} description=\"{d.Description}\""
                      + (d.Entries is { } kind ? $" entries={kind}" : "") + (d.ComputerOnly ? " computerOnly" : ""));
        foreach (var t in mods.Tabs) lines.Add($"tab {t.Id} owner={t.ModId} title={t.TitleKey}");
        foreach (var s in mods.Sections)
            lines.Add($"section {s.ModId}/{s.Id} tab={s.Tab ?? "-"} title={s.TitleKey ?? "-"} settings={string.Join(",", s.Settings)}");
    }

    static IReadOnlyList<string> Dump()
    {
        var lines = new List<string> { "[engine sections]" };
        // each registered section's key (its options items' first part and its place in settings.xml), owner and control prefix
        foreach (var e in EngineOptions.Sections.Entries)
            lines.Add($"section {e.Key} owner={e.Owner} element={e.Schema.Element} prefix={e.ControlPrefix} tab={e.Schema.Tab ?? "-"}");
        foreach (var type in EngineOptions.Sections.Entries.Select(e => e.Type).Append(typeof(InputSettings)))
        {
            var schema = SettingsSchema.Of(type);
            foreach (var s in schema.Settings)
                lines.Add($"{type.Name}.{s.Name} at={s.Where(schema.Element)} type={s.Type.Name} default={SettingValue.Format(s.Default)} min={F(s.Min)} max={F(s.Max)} "
                          + $"step={F(s.Step)} choices={(s.Choices is { } c ? string.Join("|", c) : "-")} text={s.TextKey}");
        }
        lines.Add("[base game]");
        var baseGame = BaseGame();
        DumpMods(baseGame, lines);
        lines.Add("[shipped mods]");
        var context = new AssemblyLoadContext("settings-dump", isCollectible: true);
        try
        {
            var shipped = new ModSettings();
            foreach (var (id, name) in ShippedMods)
            {
                var built = Path.Combine(AppContext.BaseDirectory, "testmods", name, "bin", name + ".dll");
                var code = context.LoadFromAssemblyPath(File.Exists(built) ? built : Path.Combine(AppContext.BaseDirectory, name + ".dll"));
                shipped.SetTitle(id, id);
                // as the mod set declares them: the stages the mod adds, then its attributes (the shipped mods add none)
                shipped.DeclareMod(id, new[] { code });
            }
            DumpMods(shipped, lines);
        }
        finally { context.Unload(); }
        lines.Add("[options plan of the base game]");
        var plan = EngineOptions.Build(baseGame, new[] { "engine.camera.forward", "core.game.pause" });
        foreach (var t in plan.Tabs) lines.Add($"tab {t.Id} owner={t.Owner} title={t.TitleKey}");
        foreach (var s in plan.Sections) lines.Add($"section {s.Id} tab={s.Tab} owner={s.Owner} title={s.TitleKey} items={string.Join(",", s.Items)}");
        return lines;
    }

    [Fact]
    public void EveryDeclaredSettingIsTheKeptDump()
    {
        var lines = Dump();
        if (Environment.GetEnvironmentVariable("SADK_SETTINGS_DUMP") is { Length: > 0 } file) File.WriteAllLines(file, lines);
        var kept = File.ReadAllLines(Path.Combine(AppContext.BaseDirectory, "Settings", "settings.txt"));
        Assert.Equal(kept, lines);
    }
}
