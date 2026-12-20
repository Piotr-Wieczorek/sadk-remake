using Sadk.Engine.Simulation;

namespace Core.Game.Navy;

/// <remarks>
/// The ships of the map editor's world (docs/remake/map-editor.md §5, §6): the game's own, without an anchorage (a match marks it
/// when it places the ship); taken off and put back for the editor's undo; remake additions.
/// </remarks>
public sealed partial class NavySystem
{
    /// <summary>
    /// The map's ships placed in the map editor's world when it is made, each where the map has it (one that later edits left
    /// without water stays, and Check map names it).
    /// </summary>
    internal void PlaceMapShipsForEditing() => World.Ids.ForSetUp(() =>
    {
        foreach (var s in mapShips) NewShip(s.Slot, s.Cell, null);
        return 0;
    });

    /// <summary>
    /// A finished ship placed in the map editor's world (<see cref="CreateShip"/> S 005b42f0); its id is of the range the map does
    /// not count (<see cref="UniqueIds.ForSetUp"/>).
    /// [decision: closed — the map editor's placing (Core.Game.Editing), on a world that stands still; a match makes a ship with CreateShip]
    /// </summary>
    internal Ship PlaceShipForEditing(int slot, MapPos cell) => World.Ids.ForSetUp(() => NewShip(slot, cell, null));

    /// <summary>
    /// Takes a ship off the map editor's world; nothing is aboard and it has no route.
    /// </summary>
    internal void DetachShip(Ship s)
    {
        ships.Remove(s);
        shipById.Remove(s.Id);
        World.Emit(s.Removed(RemoveReason.Detached));
        NumberShips();
    }

    /// <summary>
    /// Puts a ship back that <see cref="DetachShip"/> took off: the same object, id and place in the order.
    /// </summary>
    internal void ReattachShip(Ship s, int index)
    {
        ships.Insert(Math.Clamp(index, 0, ships.Count), s);
        shipById[s.Id] = s;
        NumberShips();
        World.Emit(s.Added(AddReason.Reattached));
    }

    /// <summary>
    /// Announces a player's ships anew, for a look that changed with the player's colour.
    /// </summary>
    internal void AnnounceAgain(int slot)
    {
        foreach (var s in ships)
        {
            if (s.Owner != slot) continue;
            World.Emit(s.Removed(RemoveReason.Reannounced));
            World.Emit(s.Added(AddReason.Reannounced));
        }
    }

    // the name numbers as a match gives them to the ships in their order (Counter08_IncrementWrap20 S 005c17f0)
    // [decision: closed — a step of the map editor's ships (Core.Game.Editing), on a world that stands still]
    void NumberShips()
    {
        for (int i = 0; i < PlayerTable.SlotCount; i++) Players[i].ShipNameIndex = 0;
        foreach (var s in ships)
        {
            var owner = Players[s.Owner];
            s.ShipNumber = owner.ShipNameIndex;
            owner.ShipNameIndex = NextShipName(owner.ShipNameIndex);
        }
    }
}
