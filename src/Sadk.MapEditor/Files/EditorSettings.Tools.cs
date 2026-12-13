using Core.MapEditor.Shaping;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

public sealed partial class EditorSettings
{
    /// <summary>
    /// The choices the editor keeps between sessions and runs (<see cref="ToolMemory"/>; the maintainer's tester, 2026-12-13): the
    /// View menu's overlays and regions and every mode's options, one <c>key=value</c> line each.
    /// </summary>
    public const string Choices = "core.mapeditor.tools";

    partial void DeclareTools(ModSettings s, SettingScope scope) =>
        s.String(Choices, "", scope, "The editor's view and tool choices");

    /// <summary>
    /// core.mapeditor's own choices, kept in the open editor's <see cref="EditorContext.Memory"/> (map-editor.md §2, "The user's
    /// choices"): the options the modes share (radius, strength, probability), Add's (allow replacements, a ground resource's
    /// amount, a chest's), Fill's (check texture), the categories Brushes leaves out, what the copies put down (Copy's layers,
    /// height, flips and the types left out, which Rotate and Mirror share), Copy's "Copy the selection", Rotate's players, Cliff
    /// mode's tool, and Mirror's choices (<see cref="Mirror.MirrorMode.Keep"/>). The View menu's overlays and regions are kept by the
    /// view as it shows them (<see cref="EditorView"/>).
    /// </summary>
    internal static void KeepTools(EditorContext c)
    {
        var m = c.Memory;
        m.Keep("tools.radius", () => c.Tools.Radius, v => c.Tools.Radius = v);
        m.Keep("tools.strength", () => c.Tools.Strength, v => c.Tools.Strength = v);
        m.Keep("tools.probability", () => c.Tools.Probability, v => c.Tools.Probability = v);
        m.Keep("add.replace", () => c.Objects.Replace, v => c.Objects.Replace = v);
        m.Keep("add.amount", () => c.Objects.Amount, v => c.Objects.Amount = v);
        m.Keep("add.chestamount", () => c.Objects.ChestAmount, v => c.Objects.ChestAmount = v);
        m.Keep("fill.checktexture", () => Modes.FillMode.CheckTexture, v => Modes.FillMode.CheckTexture = v);
        Modes.BrushesMode.Keep(c);
        KeepPaste(m, "paste", c.Shaping.Paste);
        Modes.CopyMode.Keep(c);
        Modes.RotateMode.Keep(c);
        Modes.CliffMode.Keep(c);
        Mirror.MirrorMode.Keep(c);
    }

    /// <summary>
    /// What a copy puts down (<see cref="PasteOptions"/>) kept under a key's prefix: each layer, the height, Replace, the flips, who the
    /// buildings and ships go to, and the types left out.
    /// </summary>
    public static void KeepPaste(ToolMemory m, string prefix, PasteOptions o)
    {
        foreach (var layer in Enum.GetValues<PasteLayer>())
            m.Keep($"{prefix}.{layer.ToString().ToLowerInvariant()}", () => o.Uses(layer), v => o.Use(layer, v));
        m.Keep($"{prefix}.height", () => o.Height, v => o.Height = v);
        m.Keep($"{prefix}.replace", () => o.Replace, v => o.Replace = v);
        m.Keep($"{prefix}.flipx", () => o.FlipX, v => o.FlipX = v);
        m.Keep($"{prefix}.flipy", () => o.FlipY, v => o.FlipY = v);
        m.Keep($"{prefix}.cliffs", () => o.Cliffs, v => o.Cliffs = v);
        m.Keep($"{prefix}.owner", () => o.Owner is { } n ? n.ToString(System.Globalization.CultureInfo.InvariantCulture) : "",
            v => o.Owner = int.TryParse(v, System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int n) ? n : null);
        m.Keep($"{prefix}.skipped", () => string.Join("|", o.Skipped.Order(StringComparer.Ordinal)), v =>
        {
            o.Skipped.Clear();
            foreach (var key in v.Split('|', StringSplitOptions.RemoveEmptyEntries)) o.Skipped.Add(key);
        });
    }
}
