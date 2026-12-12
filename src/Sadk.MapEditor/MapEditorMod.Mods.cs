using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// The mods of a map (docs/remake/map-editor.md §6.1): Edit, Mods of this map (<see cref="ModsDialog"/>), Check map's rule of them
/// (<see cref="ModChecks"/>) and the intent that sets one without the dialog.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadMods(List<IDisposable> registrations)
    {
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(ModsDialog.DialogId, "!core.mapeditor.mods.title", 110, c => new ModsDialog(c)) { RemakeOnly = true }));
        registrations.Add(ModChecks.Register());
    }

    /// <summary>
    /// <c>core.mapeditor.mods.set {mod, use, accepts?}</c>: what the open map does with a mod, <c>none</c>, <c>carried</c> or
    /// <c>required</c>, with the accepted versions as <c>mod.xml</c> writes them; applied at once, the map saved and opened again without
    /// asking where it needs other mods. For script flows and mods.
    /// </summary>
    [Handler("core.mapeditor.mods.set")]
    void SetMod(MapModParams p)
    {
        if (View is not { Context: { } c } view || !Enum.TryParse<MapModUse>(p.Use, ignoreCase: true, out var use)) return;
        // the original's files have no place for mods (map-editor.md §6.4)
        if (c.Session.Format == MapFormat.Original) { c.Say("!core.mapeditor.remakeonly"); return; }
        var plan = ModsDialog.PlanOf(c);
        plan.Choose(p.Mod, use);
        if (p.Accepts is { Length: > 0 } text)
            try { plan.Accept(p.Mod, VersionRange.Parse(text)); }
            catch (FormatException e) { c.Say(e.Message); return; }
        c.Say(view.ApplyMods(plan, ask: false));
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.mods.set</c>: the mod's id, the use, the accepted versions.
/// </summary>
public sealed record MapModParams(string Mod, string Use, string? Accepts = null);
