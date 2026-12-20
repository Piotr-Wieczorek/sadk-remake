using Core.Game.Editing;
using Core.Game.Navy;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Objects;

/// <summary>
/// Ships (docs/remake/map-editor.md §4.2, §6): one entry, the game's one kind of ship, for the chosen player. Add is the original's
/// Ships tool (<c>HandleToolClick</c> S 00604dd0 mode 18): a finished ship on a cell without one, here on water alone
/// (<see cref="MapEditing.CanPlaceShip"/>); its right button takes the ship on the cell away. A ship looks like its player's tribe's,
/// so the player needs one. Only the Remake format holds them (<see cref="MapShips"/>).
/// </summary>
[ModApi(Since = "0.3")]
public sealed partial class ShipSection() : ObjectSection(SectionId, "!core.mapeditor.objects.ships", 1000)
{
    public const string SectionId = "core.mapeditor.objects.ships";

    // the registry's ship configuration stands for the one kind of ship
    const string EntryId = BaseKinds.ShipConfigKey;

    public override bool HasPlayer => true;
    public override bool OnePerClick => true;
    public override bool RemakeOnly => true;

    static ObjectEntry Ship(int? player = null) => new(SectionId, EntryId, Locale.Fetch("!core.mapeditor.objects.ship")) { Player = player };

    public override IEnumerable<ObjectEntry> Entries(EditorContext c) => [Ship()];

    public override bool Place(EditorContext c, ObjectEntry entry, ObjectPlace at, bool replace)
    {
        if (!BuildingSection.OnlyRemake(c)) return false;
        int player = c.Objects.Player;
        if (c.Edit.TribeOf(player) is null)
        {
            c.Say(string.Format(Locale.Fetch("!core.mapeditor.placed.notribe"), player + 1));
            return false;
        }
        if (replace && c.Edit.ShipAt(at.Cell) is { } old && old.Owner != player) c.Edit.Remove(old.Id);
        if (!c.Edit.AddShip(player, at.Cell).IsValid) return false;
        if (!c.Edit.ShipFindsAnchorage(player, at.Cell))
            c.SayWithEdit(string.Format(Locale.Fetch("!core.mapeditor.placed.ship.nocoast"), player + 1, MapEditing.AnchorageReach));
        return true;
    }

    public override int Take(EditorContext c, ObjectArea area, Predicate<string>? only)
    {
        if (only?.Invoke(EntryId) == false) return 0;
        int n = 0;
        foreach (var s in c.Edit.Ships.Where(s => area.Contains(s.Cell)).ToList())
            if (c.Edit.Remove(s.Id)) n++;
        return n;
    }

    public override ObjectEntry? At(EditorContext c, ObjectPlace at) => c.Edit.ShipAt(at.Cell) is { } s ? Ship(s.Owner) : null;

    public override (IReadOnlyList<MapPos> Cells, bool Fits)? Outline(EditorContext c, ObjectEntry entry, ObjectPlace at) =>
        ([at.Cell], c.Edit.CanPlaceShip(at.Cell));
}
