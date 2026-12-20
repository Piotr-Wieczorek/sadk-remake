using Core.Game.Map;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Session.Net;

namespace Core.Game.Rendering.Lobby;

/// <summary>
/// The tribes of a room's slots as its dialog shows them: the original's three (<see cref="Keys"/>), then every other named tribe of
/// the registry (a mod's, as the free game offers them, <see cref="Entries"/>), and over it the tribe the room's map fixes for the
/// slot's start position (<see cref="FixedTribes"/>, docs/remake/map-editor.md §6), which nobody in the room changes. A slot keeps
/// its nation's id (<see cref="SessionSlot.Tribe"/>); the combo's entry is only how the dialog names it. The map's fixed tribe is
/// only shown: the room's description keeps the player's own choice (another map may free it), and the match gives the player
/// the map's tribe itself, at every peer alike (<see cref="Core.Game.PlayerTable"/>).
/// </summary>
public static class RoomTribes
{
    /// <summary>
    /// The original's room tribes in their order (S 004556c0; table S 0087a9d8), as text keys: 0 Bavarian, 1 Scots, 2 Egyptian.
    /// </summary>
    public static IReadOnlyList<string> Keys { get; } = ["!TRIBE_NAME_BAVARIAN", "!TRIBE_NAME_SCOTS", "!TRIBE_NAME_EGYPTIANS"];

    /// <summary>
    /// The tribe property names of <see cref="Keys"/> (<c>NComm_GetNationIdForTribe</c> S 004538b0 compares them exactly).
    /// </summary>
    public static IReadOnlyList<string> Names { get; } = ["Bavarian", "Scots", "Egyptian"];

    /// <summary>
    /// <c>NComm_GetNationIdForTribe</c> S 004538b0: the nation whose name is <c>Bavarian</c>, <c>Scots</c> or <c>Egyptian</c>
    /// (exact) for the original's room tribe 0, 1 or 2, -1 for any other tribe or when no nation has the name.
    /// </summary>
    public static int NationOf(Registry registry, int roomTribe)
    {
        if (roomTribe < 0 || roomTribe >= Names.Count) return -1;
        foreach (var entry in registry.Entries(BaseKinds.Tribe))
            if (entry.Definition is TribeDef def && string.Equals(def.Name, Names[roomTribe], StringComparison.Ordinal))
                return entry.Id;
        return -1;
    }

    /// <summary>
    /// The room's tribe entries with their nations: the original's three (<see cref="Keys"/>), then every other named tribe of the
    /// registry in definition order as <c>!&lt;name&gt;</c> (a mod's; the original offers only its table's), as the free game lists them
    /// (<see cref="FreeGame.FreeGameSetup.Tribes"/>).
    /// </summary>
    public static IReadOnlyList<(string Text, int Nation)> Entries(Registry? registry)
    {
        var list = new List<(string, int)>();
        for (int i = 0; i < Keys.Count; i++) list.Add((Keys[i], registry is null ? -1 : NationOf(registry, i)));
        if (registry is null) return list;
        var seen = new HashSet<string>(Names, StringComparer.Ordinal);
        foreach (var entry in registry.Entries(BaseKinds.Tribe))
            if (entry.Definition is TribeDef { Name.Length: > 0 } def && seen.Add(def.Name)) list.Add(("!" + def.Name, entry.Id));
        return list;
    }

    /// <summary>
    /// The tribe the room's map fixes for a slot: the one of its start position; null when the map leaves it free or the slot has no
    /// start position yet.
    /// </summary>
    public static int? Fixed(SessionSlot slot, IReadOnlyDictionary<int, int> map) =>
        slot.PlayerIndex != 0xff && map.TryGetValue(slot.PlayerIndex, out int tribe) ? tribe : null;

    /// <summary>
    /// A nation's entry: its index in <see cref="Entries"/>, or a text of its own for a tribe the room does not offer (an unnamed
    /// one), after them.
    /// </summary>
    public static (int Entry, string? Added) EntryOf(int tribe, Registry registry)
    {
        var entries = Entries(registry);
        for (int i = 0; i < entries.Count; i++)
            if (entries[i].Nation == tribe) return (i, null);
        return (entries.Count, registry.TryGetById(BaseKinds.Tribe, tribe, out var e) ? e.Key : "?");
    }
}
