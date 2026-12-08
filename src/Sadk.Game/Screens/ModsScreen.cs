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
/// game's own shell when no mod enters a mode). It holds no object of a mod, only manifests, so it never keeps a mod's
/// code alive.
/// </summary>
public partial class ModsScreen : VBoxContainer
{
    readonly Dictionary<string, CheckBox> boxes = new();
    readonly RichTextLabel status = new() { CustomMinimumSize = new Vector2(0, 160), FitContent = true, SelectionEnabled = true };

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
        var loaded = GameMods.Current?.Mods.Select(m => m.Id).ToHashSet() ?? new HashSet<string>();
        var mods = GameMods.Catalog.Mods.Where(m => m.Origin is not (ModOrigin.Received or ModOrigin.BuiltIn))
            .OrderBy(m => !m.Manifest.EnabledByDefault).ThenBy(m => m.Id, StringComparer.Ordinal).ToList();
        foreach (var m in mods)
        {
            var box = new CheckBox
            {
                Text = $"{m.Manifest.Title}  ({m.Id} {m.Manifest.Version}, {Locale.Fetch($"!engine.mods.ModOrigin.{m.Origin}")}"
                       + (m.ChangesSimulation ? ", " + Locale.Fetch("!engine.mods.simulation") : "") + ")",
                AutoTranslateMode = AutoTranslateModeEnum.Disabled,
                ButtonPressed = loaded.Contains(m.Id),
                TooltipText = $"{m.Manifest.Description}\n{m.Location}" + (m.Manifest.EnabledByDefault ? "\n" + Locale.Fetch("!engine.mods.ondefault") : "")
                              + string.Concat(GameMods.Catalog.Problems.Of(m.Id).Select(p => "\n" + p)),
            };
            boxes[m.Id] = box;
            list.AddChild(box);
        }
        foreach (var m in mods)
        {
            var id = m.Id;
            boxes[id].Toggled += on => Cascade(id, on);
        }
        AddChild(status);
        var lines = new List<string>();
        foreach (var p in GameMods.Catalog.Problems.Where(p => !boxes.ContainsKey(p.Owner))) lines.Add($"[color=orange]{p}[/color]");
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
            lines.AddRange(errors.Select(e => "  " + e));
            GameMods.Load(Array.Empty<string>());   // the built-in base game alone
            lines.Add(Locale.Fetch("!engine.mods.without"));
        }
        else
        {
            lines.Add(Locale.Format("!engine.mods.loaded", string.Join(", ", GameMods.Current!.Mods.Select(m => m.Source.Manifest.ToString()))));
            lines.AddRange(GameMods.Current.PatchReport);
            // a rule layer that silences the one below it (RuleSet.Resolve)
            lines.AddRange(GameMods.Current.Simulation?.Diagnostics.Warnings.Select(w => $"[color=orange]{w}[/color]") ?? Enumerable.Empty<string>());
        }
        status.Text = string.Join("\n", lines);
    }
}
