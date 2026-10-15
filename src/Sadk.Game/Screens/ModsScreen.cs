using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Sadk.Game.Screens;

/// The mods (`engine.mods`): every mod of the catalog with its version, origin and description, enabled ones ticked.
/// "Apply" unloads the loaded set in the process and loads the ticked one (decision 2026-10-15); "Back" starts again
/// (`engine.start`). It holds no object of a mod, only manifests, so it never keeps a mod's code alive.
public partial class ModsScreen : VBoxContainer
{
    readonly Dictionary<string, CheckBox> boxes = new();
    readonly RichTextLabel status = new() { CustomMinimumSize = new Vector2(0, 160), FitContent = true, SelectionEnabled = true };

    public ModsScreen(IntentEmitter intents)
    {
        AddThemeConstantOverride("separation", 8);
        var top = new HBoxContainer();
        var back = new Button { Text = "← Back" };
        back.Pressed += () => intents.Emit("engine.start");
        var apply = new Button { Text = "Apply" };
        apply.Pressed += Apply;
        top.AddChild(back);
        top.AddChild(apply);
        top.AddChild(new Label { Text = $"   mods folder: {GameMods.ModsFolder}" });
        AddChild(top);
        var scroll = new ScrollContainer { SizeFlagsVertical = SizeFlags.ExpandFill };
        var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
        scroll.AddChild(list);
        AddChild(scroll);
        var loaded = GameMods.Current?.Mods.Select(m => m.Id).ToHashSet() ?? new HashSet<string>();
        foreach (var m in GameMods.Catalog.Mods.Where(m => m.Origin != ModOrigin.Received).OrderBy(m => m.Origin != ModOrigin.BuiltIn).ThenBy(m => m.Id, StringComparer.Ordinal))
        {
            var box = new CheckBox
            {
                Text = $"{m.Manifest.Title}  ({m.Id} {m.Manifest.Version}, {m.Origin}{(m.Manifest.Simulation ? ", changes the simulation" : "")})",
                ButtonPressed = m.Origin == ModOrigin.BuiltIn || loaded.Contains(m.Id),
                TooltipText = $"{m.Manifest.Description}\n{m.Location}{(m.Manifest.EnabledByDefault ? "\non by default" : "")}",
                Disabled = m.Origin == ModOrigin.BuiltIn,
            };
            boxes[m.Id] = box;
            list.AddChild(box);
        }
        AddChild(status);
        var lines = new List<string>();
        foreach (var p in GameMods.Catalog.Problems) lines.Add($"[color=orange]{p}[/color]");
        if (GameMods.Lingering.Count > 0) lines.Add($"[color=orange]still in memory until a restart: {string.Join(", ", GameMods.Lingering)}[/color]");
        status.Text = string.Join("\n", lines);
    }

    void Apply()
    {
        var enabled = boxes.Where(kv => kv.Value.ButtonPressed && kv.Key != LoadOrder.Base).Select(kv => kv.Key).ToList();
        var (unload, errors) = GameMods.Apply(enabled);
        var lines = new List<string>();
        if (!unload.Clean) lines.Add($"[color=orange]could not be unloaded, restart to remove: {string.Join(", ", unload.StillLoaded)}[/color]");
        if (errors.Count > 0)
        {
            lines.Add("[color=red]the mods were not loaded:[/color]");
            lines.AddRange(errors.Select(e => "  " + e));
            var fallback = GameMods.Load(Array.Empty<string>());
            lines.Add(fallback.Count == 0 ? "running the base game alone" : "the base game failed too: " + string.Join("; ", fallback));
        }
        else
        {
            lines.Add($"loaded: {string.Join(", ", GameMods.Current!.Mods.Select(m => m.Source.Manifest.ToString()))}");
            lines.AddRange(GameMods.Current.PatchReport);
        }
        status.Text = string.Join("\n", lines);
    }
}
