using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Sadk.Game.Screens;

/// <summary>
/// The mods (<c>engine.mods</c>): every mod of the catalog with its version, origin and description, enabled ones ticked;
/// every one can be switched off. The base game (<c>core.game</c>, <c>core.mainmenu</c>) is part of the engine
/// (maintainer's decision 2026-10-22): built-in mods, always loaded and not listed. Ticking a mod
/// ticks the mods it requires, unticking one unticks the mods that require it. "Apply" unloads the loaded set in the
/// process and loads the ticked one (decision 2026-10-15); "Back" starts again (<c>engine.start</c>, which ends in the
/// game's own shell when no mod enters a mode). A loaded mod that holds Harmony patches has a badge (how many, how many on
/// simulation code) and the list of its patches under it, and a client-only mod that patches simulation code says that it
/// counts as a simulation mod (mod-surface.md §3.2 P7, §7 decision 6; <see cref="ModSet.PatchSummaries"/>). A ticked mod the
/// load left out (<see cref="GameMods.LeftOut"/>) keeps its tick, stands at the top of the list and says under it why it is out. The status under
/// the list names the catalog's problems, the enabled mods that are not installed and the mods still in memory; after "Apply", the load's outcome. It holds no
/// object of a mod, only manifests and names, so it never keeps a mod's code alive.
/// </summary>
public partial class ModsScreen : VBoxContainer
{
    readonly Dictionary<string, CheckBox> boxes = new();
    // each listed mod's text without its patch badge, and what stands under it: why it is left out, or the list of its patches
    readonly Dictionary<string, (string Text, RichTextLabel Note)> rows = new();
    readonly RichTextLabel status = new() { CustomMinimumSize = new Vector2(0, 160), FitContent = true, SelectionEnabled = true, BbcodeEnabled = true };

    public ModsScreen(IntentEmitter intents)
    {
        ThemeTypeVariation = ThemeVariations.ListColumn;
        AddChild(UiFonts.Style(new Label { Text = "!engine.mods.title" }, GaramondRole.Head));
        var top = new HBoxContainer();
        var back = new Button { Text = "!engine.mods.back" };
        back.Pressed += () => intents.Emit(EngineIds.Start);
        var apply = new Button { Text = "!engine.mods.apply" };
        apply.Pressed += Apply;
        top.AddChild(back);
        top.AddChild(apply);
        top.AddChild(new Label { Text = "   " + Locale.Format("!engine.mods.folder", GameMods.ModsFolder), AutoTranslateMode = AutoTranslateModeEnum.Disabled });
        AddChild(top);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(list);
        AddChild(scroll);
        // the player's choice, not what is loaded: a mod left out keeps its tick and its row says why it is out
        var chosen = GameMods.Chosen.ToHashSet(StringComparer.Ordinal);
        var mods = GameMods.Catalog.Mods.Where(m => m.Origin is not (ModOrigin.Received or ModOrigin.BuiltIn))
            .OrderBy(m => !GameMods.LeftOut.Any(o => o.Id == m.Id)).ThenBy(m => !m.Manifest.EnabledByDefault).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        foreach (var m in mods)
        {
            var text = $"{m.Manifest.Title}  ({m.Id} {m.Manifest.Version}, {Locale.Fetch($"!engine.mods.ModOrigin.{m.Origin}")}"
                       + (m.ChangesSimulation ? ", " + Locale.Fetch("!engine.mods.simulation") : "") + ")";
            var box = new CheckBox
            {
                Text = text,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                ButtonPressed = chosen.Contains(m.Id),
                TooltipText = $"{m.Manifest.Description}\n{m.Location}" + (m.Manifest.EnabledByDefault ? "\n" + Locale.Fetch("!engine.mods.ondefault") : "")
                              + string.Concat(GameMods.Catalog.Problems.Of(m.Id).Select(p => "\n" + p)),
            };
            var note = new RichTextLabel
            {
                FitContent = true, BbcodeEnabled = true, SelectionEnabled = true, Visible = false,
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
            };
            boxes[m.Id] = box;
            rows[m.Id] = (text, note);
            list.AddChild(box);
            list.AddChild(note);
        }
        ShowNotes();
        foreach (var m in mods)
        {
            var id = m.Id;
            boxes[id].Toggled += on => Cascade(id, on);
        }
        AddChild(status);
        var lines = new List<string>();
        foreach (var p in GameMods.Catalog.Problems.Where(p => !boxes.ContainsKey(p.Owner))) lines.Add($"[color=orange]{Escape(p.ToString())}[/color]");
        lines.AddRange(LeftOutWithoutARow());
        if (GameMods.Lingering.Count > 0) lines.Add($"[color=orange]{Locale.Format("!engine.mods.lingering", string.Join(", ", GameMods.Lingering))}[/color]");
        status.Text = string.Join("\n", lines);
    }

    /// <summary>
    /// On: the mods it requires come on too; off: the mods that require it go off too.
    /// </summary>
    void Cascade(string id, bool on)
    {
        var related = on
            ? GameMods.Catalog.Find(id)?.Manifest.Dependencies.Where(d => d.Kind == DependencyKind.Requires).Select(d => d.Id) ?? Array.Empty<string>()
            : GameMods.Catalog.Mods.Where(m => m.Manifest.Dependencies.Any(d => d.Kind == DependencyKind.Requires && d.Id == id)).Select(m => m.Id);
        foreach (var other in related.ToList())
            if (boxes.TryGetValue(other, out var box) && box.ButtonPressed != on) box.ButtonPressed = on;   // toggles on in turn
    }

    void Apply()
    {
        var enabled = boxes.Where(kv => kv.Value.ButtonPressed).Select(kv => kv.Key).ToList();
        var (unload, errors) = GameMods.Apply(enabled);
        var lines = new List<string>();
        if (!unload.Clean) lines.Add($"[color=orange]{Locale.Format("!engine.mods.notunloaded", string.Join(", ", unload.StillLoaded))}[/color]");
        if (errors.Count > 0)
        {
            lines.Add($"[color=red]{Locale.Fetch("!engine.mods.notloaded")}[/color]");
            lines.AddRange(errors.Select(e => "  " + Escape(e.ToString())));
            GameMods.Load(Array.Empty<string>());   // the built-in base game alone
            lines.Add(Locale.Fetch("!engine.mods.without"));
        }
        else
        {
            lines.Add(Locale.Format("!engine.mods.loaded", string.Join(", ", GameMods.Current!.Mods.Select(m => m.Source.Manifest.ToString()))));
            if (GameMods.LeftOut.Any(m => boxes.ContainsKey(m.Id))) lines.Add($"[color=orange]{Locale.Fetch("!engine.mods.someleftout")}[/color]");
            lines.AddRange(LeftOutWithoutARow());
            // the patches are listed under their mods; two transpilers on one method concern two mods
            lines.AddRange(ModPatchReport.Warnings(GameMods.Current.Patches).Select(w => $"[color=orange]{Escape(w)}[/color]"));
            // a rule layer that silences the one below it (RuleSet.Resolve)
            lines.AddRange(GameMods.Current.Simulation?.Diagnostics.Warnings.Select(w => $"[color=orange]{Escape(w.ToString())}[/color]") ?? Enumerable.Empty<string>());
        }
        status.Text = string.Join("\n", lines);
        ShowNotes();
    }

    // enabled mods that are not installed have no row: the status names them
    IEnumerable<string> LeftOutWithoutARow() =>
        GameMods.LeftOut.Where(m => !boxes.ContainsKey(m.Id)).Select(m => $"[color=orange]{Escape(m.Text)}[/color]");

    // data in the status and the patch lists (an owner in brackets, a patch's [surface, side]) is text, not BBCode
    static string Escape(string text) => text.Replace("[", "[lb]");

    /// <summary>
    /// What stands under each row: why a ticked mod is left out (<see cref="LeftOutMod.Text"/>), or a loaded mod's patches
    /// (<see cref="ModSet.PatchSummaries"/>), whose badge follows its text; a mod with neither has nothing.
    /// </summary>
    void ShowNotes()
    {
        var summaries = GameMods.Current?.PatchSummaries().ToDictionary(s => s.Mod) ?? new Dictionary<string, ModPatchSummary>();
        var leftOut = GameMods.LeftOut.ToDictionary(m => m.Id);
        foreach (var (id, (text, note)) in rows)
        {
            if (leftOut.TryGetValue(id, out var gone))
            {
                boxes[id].Text = text + "  ·  " + Locale.Fetch("!engine.mods.leftout");
                note.Text = $"[indent][color=orange]{Escape(gone.Text)}[/color][/indent]";
                note.Visible = true;
                continue;
            }
            if (!summaries.TryGetValue(id, out var summary))
            {
                boxes[id].Text = text;
                note.Visible = false;
                continue;
            }
            boxes[id].Text = text + "  ·  " + Locale.Format("!engine.mods.patches", summary.Patches.Count, summary.SimulationCount);
            var lines = summary.Patches.Select(p => $"[indent]{Escape(p.ToString())}[/indent]").ToList();
            if (summary.CountsAsSimulationMod) lines.Add($"[indent][color=orange]{Locale.Fetch("!engine.mods.patchsimmod")}[/color][/indent]");
            note.Text = string.Join("\n", lines);
            note.Visible = true;
        }
    }
}
