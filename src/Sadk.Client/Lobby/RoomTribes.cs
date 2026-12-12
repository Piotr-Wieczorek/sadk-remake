using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// The tribes of a room's slots as its dialog shows them: the room's own choice of three (<see cref="Keys"/>), and over it the
/// tribe the room's map fixes for the slot's start position (<see cref="FixedTribes"/>, docs/remake/map-editor.md §6), which nobody
/// in the room changes. Only shown: the room's description keeps the player's own choice (another map may free it), and the match
/// gives the player the map's tribe itself, at every peer alike (<see cref="Core.Game.PlayerTable"/>).
/// </summary>
public static class RoomTribes
{
    /// <summary>
    /// The original's room tribes in their order (S 004556c0; table S 0087a9d8), as text keys: 0 Bavarian, 1 Scots, 2 Egyptian.
    /// </summary>
    public static IReadOnlyList<string> Keys { get; } = ["!TRIBE_NAME_BAVARIAN", "!TRIBE_NAME_SCOTS", "!TRIBE_NAME_EGYPTIANS"];

    /// <summary>
    /// The tribe the room's map fixes for a slot: the one of its start position; null when the map leaves it free or the slot has no
    /// start position yet.
    /// </summary>
    public static int? Fixed(SessionSlot slot, IReadOnlyDictionary<int, int> map) =>
        slot.PlayerIndex != 0xff && map.TryGetValue(slot.PlayerIndex, out int tribe) ? tribe : null;

    /// <summary>
    /// A tribe's entry: its index in <see cref="Keys"/>, or a text of its own for a tribe the room does not offer (a mod's), as the
    /// free game names it (<c>!&lt;name&gt;</c>).
    /// </summary>
    public static (int Entry, string? Added) EntryOf(int tribe, Registry registry)
    {
        for (int i = 0; i < Keys.Count; i++)
            if (NetSession.NationForTribe(registry, (sbyte)i) == tribe) return (i, null);
        return (Keys.Count, registry.TryGetById(BaseKinds.Tribe, tribe, out var e) && e.Definition is TribeDef { Name.Length: > 0 } def
            ? "!" + def.Name
            : e?.Key ?? "?");
    }
}
