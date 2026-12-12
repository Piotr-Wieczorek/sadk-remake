using Sadk.Engine.Mods;

namespace Core.MapEditor;

public sealed partial class EditorSession
{
    /// <summary>
    /// The mods the map carries and requires (docs/remake/map-editor.md §6.1), as the next save writes them.
    /// </summary>
    public MapMods Mods { get; private set; } = MapMods.None;

    /// <summary>
    /// The code of the map its author knows, which is not asked about again after a save (map-editor.md §6.3).
    /// </summary>
    public MapCodeTrust CodeTrust { get; private set; } = new();

    // the mods of the package the map was read from
    internal void ReadMods(MapMods read) => Mods = read;

    /// <summary>
    /// Gives the map other mods, one undo step; inside an open edit it joins the edit's.
    /// </summary>
    public void SetMods(MapMods mods)
    {
        if (mods.Same(Mods)) return;
        var step = new ModsChange(this, Mods, mods);
        step.Redo();
        History.Add(step);
    }

    sealed class ModsChange(EditorSession session, MapMods before, MapMods after) : IHistoryStep
    {
        public string Name => "!core.mapeditor.mods.title";
        public long Bytes => before.Files.Values.Concat(after.Files.Values).Distinct().Sum(b => (long)b.Length);
        public void Undo() => session.Mods = before;
        public void Redo() => session.Mods = after;
    }
}
