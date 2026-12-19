using Core.MapEditor.Content;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Text;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    // EditorView.ApplyContent, for the content dialogs and intents
    internal Func<OwnContent, string, bool, string>? ContentApplier { get; set; }

    /// <summary>
    /// Gives the map other own textures and sounds (docs/remake/map-editor.md §4.4, §4.2): the content mod in its mods, one undo step;
    /// the map is then saved and opened again with the mod in its set, since the registry gets its entries only when the mods load.
    /// Returns what to say.
    /// </summary>
    /// <param name="content">the map's own content as it is to be</param>
    /// <param name="done">what to say once it is made (a text key or plain text)</param>
    /// <param name="ask">false: saved and opened again without the question the first time</param>
    public string ApplyContent(OwnContent content, string done, bool ask = true) =>
        ContentApplier?.Invoke(content, done, ask) ?? Locale.Fetch("!core.mapeditor.content.noeditor");
}

/// <summary>
/// The map's own content made part of the map (docs/remake/map-editor.md §4.4, §4.2): the content mod among the map's mods
/// (<see cref="OwnContent.ApplyTo"/>), then, since the registry has a mod's entries only once the mod is loaded, the map saved and
/// opened again with the mod in its set, as Mods of this map does (<see cref="ApplyMods"/>). The first time in a run the editor says so in
/// plain words and waits for the yes; afterwards it says it in the status bar.
/// </summary>
public sealed partial class EditorView
{
    // whether the user has been told once in this run that a texture or sound of their own saves the map and opens it again
    static bool reopenSaid;

    string ApplyContent(OwnContent content, string done, bool ask)
    {
        if (Context is not { } c || Ui is null) return "";
        var s = c.Session;
        if (s.Format != MapFormat.Remake) return Locale.Fetch("!core.mapeditor.remakeonly");
        if (s.Edit.Open is not null) return Locale.Fetch("!core.mapeditor.file.editopen");
        var mods = content.ApplyTo(s.Mods);
        if (mods.Same(s.Mods)) return Locale.Fetch("!core.mapeditor.dialog.nothing");
        GD.Print($"core.mapeditor: the map's own content {content.ModId}: textures [{string.Join(", ", content.Textures.Select(t => t.Key))}], " +
            $"looks [{string.Join(", ", content.Looks.Select(l => l.Key))}], sounds [{string.Join(", ", content.Sounds.Select(x => x.Key))}]");
        bool again = false;
        if (c.Mod.Maps is { } maps)
        {
            var installed = maps.Installed();
            var set = MapModSet.For(mods.Brings, installed.Catalog, installed.Enabled, withCode: true);
            var problems = set.Missing.Select(m => m.Text).ToList();
            if (problems.Count == 0) problems.AddRange(LoadOrder.Resolve(set.Catalog, set.Enabled).Errors.Errors.Select(e => e.ToString()));
            if (problems.Count > 0) return string.Format(Locale.Fetch("!core.mapeditor.mods.wontload"), string.Join("\n", problems));
            again = set.Key != installed.MapSet;
        }
        if (!again)
        {
            s.SetMods(mods);
            return Locale.Fetch(done);
        }
        void Go()
        {
            reopenSaid = true;
            // the content was made against the mods as they are now; a change meanwhile (an undo) is not overwritten
            s.SetMods(content.ApplyTo(s.Mods));
            Save(OpenAgain);
        }
        if (!ask || reopenSaid)
        {
            Go();
            return Locale.Fetch("!core.mapeditor.content.reopening");
        }
        EditorDialogs.Confirm(Ui, Locale.Fetch("!core.mapeditor.content.reopen"), Go);
        return Locale.Fetch("!core.mapeditor.content.asked");
    }
}
