using System.Text;
using Core.MapEditor.Import;
using Core.MapEditor.Logic;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// File, Import (docs/remake/map-editor.md §6.5): the file chosen, the map made by the importer (<see cref="MapImporters"/>: the
/// DnG import, a mod's) and opened as a new map (its session put aside and taken up again, as File, New does), then the import's
/// report shown and logged, with the swap presets it offers (<see cref="MapImported.Offers"/>) as links that open Swap objects
/// with them.
/// </summary>
public sealed partial class EditorView
{
    /// <summary>
    /// Imports <paramref name="file"/> with the importer of the id after asking about unsaved changes; without a file a file dialog
    /// asks for one.
    /// </summary>
    /// <param name="importer">the importer's id (<see cref="MapImporters.Registry"/>)</param>
    /// <param name="file">the file to import</param>
    /// <param name="format">the new map's format's id; null: the default (<see cref="MapFormats.Default"/>)</param>
    public void ImportMap(string importer, string? file, string? format)
    {
        if (MapImporters.Registry.Get(importer) is not { } type)
        {
            GD.PushWarning($"core.mapeditor: no importer {importer} is registered");
            return;
        }
        AskUnsaved(() =>
        {
            if (file is { Length: > 0 }) Import(type, file, format);
            else Pick(type, format);
        });
    }

    void Pick(MapImporter type, string? format)
    {
        if (Ui is null) return;
        var fd = new FileDialog
        {
            Title = Locale.Fetch(type.Pick ?? type.Text), Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile, Filters = type.Filters.ToArray(), UseNativeDialog = false,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        fd.FileSelected += f => Import(type, f, format);
        EditorDialogs.Show(Ui, fd, new Vector2I(720, 480));
    }

    void Import(MapImporter type, string file, string? format)
    {
        if (Context is not { } c || c.Mod.Simulation is not { } catalog) return;
        var name = EditorMaps.Sanitize(Path.GetFileNameWithoutExtension(file));
        if (name.Length == 0) name = "import";
        MapImported result;
        try
        {
            result = type.Import(new MapImportRequest(catalog, c.Registry, c.Render.Vfs, file, name)
            {
                TribeSetup = c.TribeSetup, Obsolete = c.ObjectData.Obsolete,
            });
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                                      or ArgumentException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.import.failed"), Path.GetFileName(file), e.Message));
            GD.PrintErr($"core.mapeditor: {file}: {e.Message}");
            return;
        }
        var session = result.Session;
        session.Format = MapFormats.Find(format) ?? MapFormats.Default;
        // the imported map is work that is not saved yet: leaving it asks first
        session.History.Touch();
        GD.Print($"core.mapeditor: {file} imported");
        foreach (var line in result.Report) GD.Print("core.mapeditor:   " + line);
        mod.PendingImport = new ImportShown(type, result, session.Edit.Map.Width, session.Edit.Map.Height);
        mod.Stash(new EditorStash(session, c.ModeId, OverlaysShown.ToList(), null, back, null));
        intents.Emit(Intent.Parse("core.mapeditor.open?resume=true"));
    }

    // after the new map's view entered the tree: the import's report, once
    void ShowPendingImport(EditorContext c)
    {
        if (mod.PendingImport is not { } shown || Ui is null) return;
        mod.PendingImport = null;
        var r = shown.Imported;
        if (shown.Importer.Done is { } done) c.Say(string.Format(Locale.Fetch(done), r.Name, shown.Width, shown.Height));
        var text = new StringBuilder();
        foreach (var line in r.Report) text.Append(Escape(line)).Append('\n');
        var presets = c.Presets(SwapDialog.Kind);
        foreach (var id in r.Offers)
            if (presets.Get(id) is { } p)
                text.Append('\n').Append($"[url=offer:{id}]").Append(Escape(string.Format(Locale.Fetch("!core.mapeditor.import.offer"), p.DisplayName)))
                    .Append("[/url]");
        EditorDialogs.Text(Ui, shown.Importer.Title ?? shown.Importer.Text, text.ToString(), meta =>
        {
            if (meta.StartsWith("offer:", StringComparison.Ordinal)) OpenDialog(SwapDialog.DialogId)?.ChoosePreset(meta["offer:".Length..]);
        });
    }

    static string Escape(string s) => s.Replace("[", "[lb]");
}

/// <summary>
/// An import waiting for the new map's view (<see cref="MapEditorMod.PendingImport"/>): its importer, what it made and the map's
/// size.
/// </summary>
internal sealed record ImportShown(MapImporter Importer, MapImported Imported, int Width, int Height);
