using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── The map's sections nobody reads (map-editor.md §6; World.KeptSections) ───────────────────────────────────────

    /// <summary>
    /// Takes a section that no loaded mod reads out of the map (<see cref="World.KeptSections"/>; the Original format holds none);
    /// false when the map keeps none of the id. A section a loaded mod owns goes with what it holds, through that mod's own edits.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool DropKeptSection(string id)
    {
        Require();
        if (World.KeptSections.FirstOrDefault(s => s.Id == id) is not { } section) return false;
        Apply(new KeptSectionChange(section));
        return true;
    }

    sealed record KeptSectionChange(MapSection Section) : IEditChange
    {
        public void Undo(World world) => world.KeepSection(Section.Id, Section);

        public void Redo(World world) => world.KeepSection(Section.Id, null);
    }
}
