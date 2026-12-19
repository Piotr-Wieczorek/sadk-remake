using Sadk.Engine.Mods;
using Core.Game.Rendering.Terrain;
using Core.MapEditor.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Text;

namespace Core.MapEditor;

/// <summary>
/// The map's own ground looks (docs/remake/map-editor.md §4.5): Edit, Ground looks (<see cref="GroundLooksDialog"/>) and the intents
/// that try and keep a look without the dialog's rows, for script flows and mods.
/// </summary>
public sealed partial class MapEditorMod
{
    partial void LoadLooks(Registrar to, List<IDisposable> registrations)
    {
        to.Register(MapEditorParts.Dialogs, new EditorDialogType(GroundLooksDialog.DialogId, "!core.mapeditor.looks.title", 130,
            c => new GroundLooksDialog(c)) { RemakeOnly = true });
    }

    /// <summary>
    /// <c>core.mapeditor.looks.preview {look?, from?, title?, part?, light?, cube?, mirror?, on?}</c>: Edit, Ground looks opened with the map's
    /// own look of the key <c>look</c>, or a new one started from the table's look <c>from</c> (its number or name), its rows set from the
    /// rest (<c>part</c>: a file whose text is the type part; <c>on</c>: the pattern it is tried on, by name) and tried on the ground.
    /// </summary>
    [Handler("core.mapeditor.looks.preview")]
    void PreviewLook(LookParams p)
    {
        if (View?.Context is not { } c || c.OpenDialog(GroundLooksDialog.DialogId) is not GroundLooksDialog d) return;
        try
        {
            if (!Start(c, d, p)) return;
            d.Take(p.Apply(d.Look));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { d.Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message)); }
    }

    /// <summary>
    /// <c>core.mapeditor.looks.keep {look?, from?, title?, part?, light?, cube?, mirror?}</c>: a look of the map's own made (or the one of
    /// <c>look</c> changed) as <c>core.mapeditor.looks.preview</c> sets it, once it compiles; the map saved and opened again without asking.
    /// </summary>
    [Handler("core.mapeditor.looks.keep")]
    void KeepLook(LookParams p)
    {
        if (View?.Context is not { } c || c.OpenDialog(GroundLooksDialog.DialogId) is not GroundLooksDialog d) return;
        try
        {
            if (!Start(c, d, p)) return;
            d.Take(p.Apply(d.Look));
            if (d.Errors.Count > 0)
            {
                c.Say(Locale.Fetch("!core.mapeditor.looks.fixfirst"));
                return;
            }
            c.Say(OwnLookEdits.Keep(c, d.Look, ask: false));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { d.Say(string.Format(Locale.Fetch("!core.mapeditor.dialog.failed"), e.Message)); }
    }

    static bool Start(EditorContext c, GroundLooksDialog d, LookParams p)
    {
        if (p.Look is { Length: > 0 } key)
        {
            if (c.Session.OwnContent?.Look(key) is null)
            {
                d.Say(string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), key));
                return false;
            }
            d.Choose(key);
        }
        else
        {
            d.Choose(null);
            var types = TerrainTypes.Read(c.Render.Document(TerrainTypes.Path));
            if (p.From is { Length: > 0 } from && (types.NumberOf(from) is not { } n || !d.StartFrom(n)))
            {
                d.Say(string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), from));
                return false;
            }
        }
        if (p.On is { Length: > 0 } on && !d.TryOn(on)) d.Say(string.Format(Locale.Fetch("!core.mapeditor.content.unknown"), on));
        return true;
    }

    /// <summary>
    /// The parameters of <c>core.mapeditor.looks.preview</c> and <c>.keep</c>; what is not given keeps the started look's value.
    /// </summary>
    public sealed record LookParams(string? Look = null, string? From = null, string? Title = null, string? Part = null, string? Light = null,
        string? Cube = null, string? Mirror = null, string? On = null)
    {
        /// <summary>
        /// The look with what the parameters give (<c>part</c> read from its file).
        /// </summary>
        public OwnLook Apply(OwnLook look) => look with
        {
            Title = Title ?? look.Title, Part = Part is { Length: > 0 } file ? File.ReadAllText(file) : look.Part, Light = Light ?? look.Light,
            EnvironmentCube = Cube is { Length: > 0 } cube ? bool.Parse(cube) : look.EnvironmentCube,
            Mirror = Mirror is { Length: > 0 } mirror ? bool.Parse(mirror) : look.Mirror,
        };
    }
}
