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
    /// Whether a ground resource lies on a pattern, by the goods' <c>textures</c> in <see cref="ObjectData"/> (null: the good names
    /// none); the map's edit asks it when a texture is painted (<see cref="Core.Game.Editing.MapEditing.ResourceGround"/>).
    /// </summary>
    bool? ResourceGround(int good, int pattern)
    {
        if (!Registry.TryGetById(Sadk.Engine.Content.BaseKinds.Good, good, out var g) || ObjectData.GroundOf(g.Key) is not { } textures) return null;
        return Registry.TryGetById(Sadk.Engine.Content.BaseKinds.Pattern, pattern, out var p) && textures.Contains(p.Key);
    }

    /// <summary>
    /// The brush list (map-editor.md §4.2): the mods' brushes and the user's
    /// (<c>&lt;user data&gt;/mapeditor/brushes/</c>). The chosen brush follows a brush of the user's that moves to the id of its
    /// new name (<see cref="BrushStore.Moved"/>).
    /// </summary>
    public BrushStore Brushes
    {
        get
        {
            if (brushes is not null) return brushes;
            brushes = BrushStore.Load(Render.Vfs, Registry,
                System.IO.Path.Combine(Sadk.Engine.UserData.Root, "mapeditor", "brushes"), m => Godot.GD.PushWarning(m));
            Pick.Brush = brushes.Follow(Pick.Brush);
            brushes.Moved += (old, now) =>
            {
                if (Pick.Brush == old) Pick.Brush = now;
            };
            return brushes;
        }
    }

    /// <summary>
    /// The object list's pictures (map-editor.md §4.2), made once and kept while the editor is open.
    /// </summary>
    public ObjectPictures Pictures => pictures ??= new ObjectPictures(this);

    /// <summary>
    /// The editor's own random numbers (probability, brushes, scatter): never the simulation's generator, as the original
    /// editor draws from the C runtime's <c>rand()</c> (map-editor-devtools.md §3.5), since nothing of the editor is lockstep.
    /// </summary>
    public Random ToolRandom { get; } = new();
}
