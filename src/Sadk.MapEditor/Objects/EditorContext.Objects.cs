using Core.MapEditor.Objects;

namespace Core.MapEditor;

public sealed partial class EditorContext
{
    ObjectChoice? objects;
    ObjectData? objectData;
    BrushStore? brushes;
    ObjectPictures? pictures;

    /// <summary>
    /// What the object list has chosen (docs/remake/map-editor.md §4.2): the section, the entry, the player, the biome.
    /// </summary>
    public ObjectChoice Objects => objects ??= new ObjectChoice(Pick);

    /// <summary>
    /// The object list's data (<c>mapeditor/objects.xml</c>): the biomes and the ground resources.
    /// </summary>
    public ObjectData ObjectData => objectData ??= ObjectData.Read(Render.Vfs);

    /// <summary>
    /// The brush list (map-editor.md §4.2): the original's scatter presets, the mods' brushes and the user's
    /// (<c>&lt;user data&gt;/mapeditor/brushes/</c>).
    /// </summary>
    public BrushStore Brushes => brushes ??= BrushStore.Load(Render.Vfs, Registry,
        System.IO.Path.Combine(Sadk.Engine.UserData.Root, "mapeditor", "brushes"), m => Godot.GD.PushWarning(m));

    /// <summary>
    /// The object list's pictures (map-editor.md §4.2), made once and kept while the editor is open.
    /// </summary>
    public ObjectPictures Pictures => pictures ??= new ObjectPictures(this);

    /// <summary>
    /// The map's named points (map-editor.md §4.2): the editor's own data, kept in its file beside the map. The session's
    /// (<see cref="EditorSession.NamedPoints"/>), so an edit of them undoes on the same list after the view was built again.
    /// </summary>
    public NamedPoints NamedPoints => Session.NamedPoints;

    /// <summary>
    /// The editor's own random numbers (probability, brushes, scatter): never the simulation's generator, as the original
    /// editor draws from the C runtime's <c>rand()</c> (map-editor-devtools.md §3.5), since nothing of the editor is lockstep.
    /// </summary>
    public Random ToolRandom { get; } = new();
}
