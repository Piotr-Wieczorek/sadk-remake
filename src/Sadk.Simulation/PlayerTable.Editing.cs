using Core.Game.Map;
using Core.Game.Navy;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

public sealed partial class Player
{
    /// <summary>
    /// Gives the slot what a map object of its player needs (its index, colour, kind, tribe and team) and leaves it inactive: the
    /// map editor's world has owners, but nobody plays in it (<see cref="PlayerTable.SeatForEditing"/>). False when it had all of
    /// it already.
    /// </summary>
    internal bool Seat(MatchSlot slot, RegistryEntry? tribe)
    {
        if (Index == Slot && Name == slot.Name && Kind == slot.Kind && TribeId == slot.Tribe && Tribe == tribe && Team == slot.Team
            && ColorIndex == slot.Colour) return false;
        (Index, Name, Kind, TribeId, Tribe, Team, ColorIndex) = (Slot, slot.Name, slot.Kind, slot.Tribe, tribe, slot.Team, slot.Colour);
        return true;
    }
}

public sealed partial class PlayerTable
{
    /// <summary>
    /// The players of the map editor's world (docs/remake/map-editor.md §6): every slot as the map info has it, so the map's
    /// buildings, ships and their flags have an owner with a tribe and a colour. No slot is active: no start building, no computer
    /// player, no sight, no update, no building spots recomputed for it. Called when the editor's world is made and whenever a slot
    /// changes; a changed player is announced, and then what stands on the map for it, whose look follows its colour (a ship's its tribe too).
    /// </summary>
    internal void SeatForEditing()
    {
        var map = World.System<MapSystem>();
        if (!map.IsSetUp) return;
        for (int i = 0; i < players.Length; i++)
        {
            var slot = map.Info.Slots[i];
            RegistryEntry? tribe = null;
            if (slot.Tribe != -1 && World.Registry is { } r && r.TryGetById(BaseKinds.Tribe, slot.Tribe, out var t)) tribe = t;
            var p = players[i];
            var look = (p.ColorIndex, p.Tribe);
            if (!p.Seat(slot, tribe)) continue;
            World.Emit(new PlayerAdded(i, p.Name, false, p.Kind, tribe, p.ColorIndex, p.Team));
            if (look == (p.ColorIndex, p.Tribe)) continue;
            if (World.TryGetSystem<VillageSystem>(out var village)) village.AnnounceAgain(i);
            if (World.TryGetSystem<NavySystem>(out var navy)) navy.AnnounceAgain(i);
        }
    }
}
