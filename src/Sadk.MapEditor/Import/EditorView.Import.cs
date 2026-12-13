using System.Text;
using Core.MapEditor.Import;
using Core.MapEditor.Logic;
using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// File, Import DnG map (docs/remake/map-editor.md §6.5): the file chosen, the map imported (<see cref="DngImport"/>) and opened
/// as a new map (its session put aside and taken up again, as File, New does), then the import's report shown and logged, with
/// the swap presets the import offers (<see cref="DngImportRules.Offers"/>) as links that open Swap objects with them.
/// </summary>
public sealed partial class EditorView
{
    /// <summary>
    /// Imports the DnG map <paramref name="file"/> after asking about unsaved changes; without a file a file dialog asks for one.
    /// </summary>
    /// <param name="file">the DnG map's <c>.s2m</c> (its container, or the file decrypted)</param>
    /// <param name="format">the new map's format, <c>remake</c> (the default) or <c>original</c></param>
    public void ImportDng(string? file, string? format) => AskUnsaved(() =>
    {
        if (file is { Length: > 0 }) Import(file, format);
        else PickDng(format);
    });

    void PickDng(string? format)
    {
        if (Ui is null) return;
        var fd = new FileDialog
        {
            Title = Locale.Fetch("!core.mapeditor.import.pick"), Access = FileDialog.AccessEnum.Filesystem,
            FileMode = FileDialog.FileModeEnum.OpenFile, Filters = ["*.s2m"], UseNativeDialog = false,
            AutoTranslateMode = AutoTranslateModeEnum.Disabled,
        };
        fd.FileSelected += f => Import(f, format);
        EditorDialogs.Show(Ui, fd, new Vector2I(720, 480));
    }

    void Import(string file, string? format)
    {
        if (Context is not { } c || c.Mod.Simulation is not { } catalog) return;
        var name = EditorMaps.Sanitize(Path.GetFileNameWithoutExtension(file));
        if (name.Length == 0) name = "dng";
        var rules = DngImportRules.Read(c.Render.Vfs, m => GD.PushWarning($"core.mapeditor: {m}")) with { Obsolete = c.ObjectData.Obsolete };
        DngImportResult result;
        try
        {
            result = DngImport.Convert(DngImport.Read(file, c.Registry), name, catalog, c.Registry, rules, c.TribeSetup);
        }
        catch (Exception e) when (e is IOException or InvalidDataException or UnauthorizedAccessException or InvalidOperationException
                                      or ArgumentException)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.import.failed"), Path.GetFileName(file), e.Message));
            GD.PrintErr($"core.mapeditor: {file}: {e.Message}");
            return;
        }
        var session = result.Session;
        session.Format = string.Equals(format, "original", StringComparison.OrdinalIgnoreCase) ? MapFormat.Original : MapFormat.Remake;
        // the imported map is work that is not saved yet: leaving it asks first
        session.History.Touch();
        GD.Print($"core.mapeditor: {file} imported");
        foreach (var line in result.Report.Lines()) GD.Print("core.mapeditor:   " + line);
        mod.PendingImport = new ImportShown(result.Report, rules.Offers);
        mod.Stash(new EditorStash(session, c.ModeId, OverlaysShown.ToList(), null, back, null));
        intents.Emit(Intent.Parse("core.mapeditor.open?resume=true"));
    }

    // after the new map's view entered the tree: the import's report, once
    void ShowPendingImport(EditorContext c)
    {
        if (mod.PendingImport is not { } shown || Ui is null) return;
        mod.PendingImport = null;
        var r = shown.Report;
        c.Say(string.Format(Locale.Fetch("!core.mapeditor.import.done"), r.Name, r.Width, r.Height));
        var text = new StringBuilder();
        foreach (var line in r.Lines()) text.Append(Escape(line)).Append('\n');
        var presets = c.Presets(SwapDialog.Kind);
        foreach (var id in shown.Offers)
            if (presets.Get(id) is { } p)
                text.Append('\n').Append($"[url=offer:{id}]").Append(Escape(string.Format(Locale.Fetch("!core.mapeditor.import.offer"), p.DisplayName)))
                    .Append("[/url]");
        EditorDialogs.Text(Ui, "!core.mapeditor.import.title", text.ToString(), meta =>
        {
            if (meta.StartsWith("offer:", StringComparison.Ordinal)) OpenDialog(SwapDialog.DialogId)?.ChoosePreset(meta["offer:".Length..]);
        });
    }

    static string Escape(string s) => s.Replace("[", "[lb]");
}

/// <summary>
/// An import's report waiting for the new map's view (<see cref="MapEditorMod.PendingImport"/>), with the presets it offers.
/// </summary>
internal sealed record ImportShown(DngImportReport Report, IReadOnlyList<string> Offers);
