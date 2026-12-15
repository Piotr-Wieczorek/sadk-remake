using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── Start positions (map-editor.md §4.3, Start positions; MapInfo's start positions and slots, map-format.md §4.2) ───

    /// <summary>
    /// The start positions in map order: start position i is player slot i's, where the headquarters stands at a new game's
    /// start.
    /// </summary>
    public IReadOnlyList<MapPos> StartPositions => Map.Info.StartPositions;

    /// <summary>
    /// The eight player slots of the map info (kind, tribe, colour, team, computer level, name).
    /// </summary>
    public IReadOnlyList<MatchSlot> PlayerSlots => Map.Info.Slots;

    /// <summary>
    /// The original editor's Start Positions tool, left button (<c>nMenu::Debug::HandleToolClick</c> S 00604dd0, mode 1): when the
    /// cell is not a start position yet (<c>MapInfo::HasStartPosition</c> S 00529870), it is appended
    /// (<c>MapInfo::AddStartPosition</c> S 005294c0) and becomes the start position of the next player without one; no terrain
    /// test and no upper count, as the original's. Its player, when closed, is seated (<see cref="Seated"/>). Returns the new
    /// start position's index, or −1 when the cell was one already or lies outside the map.
    /// </summary>
    [ModApi(Since = "0.3")]
    public int AddStartPosition(MapPos cell)
    {
        Require();
        if (!Map.InMap(cell) || StartPositions.Contains(cell)) return -1;
        var after = StartPositions.Append(cell).ToArray();
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), after, Slots(), Seated(Slots(), after.Length)));
        return after.Length - 1;
    }

    /// <summary>
    /// The slots with the players of the first <paramref name="starts"/> start positions seated: a closed one (<see cref="SlotKind.Closed"/>,
    /// every slot of a new map, <c>MapInfo::Reset</c> S 0052b8d0) becomes the local human for player 1 and a computer for every
    /// other, as in every shipped map, so a free game on the map starts with its rows open (<c>FreeGamePanel::SetMap</c>
    /// S 005e8410 keeps the map's closed and computer kinds). The remake's own: the original editor's tool leaves the slots as
    /// they are, and the free game then shows every row but the player's closed.
    /// </summary>
    static MatchSlot[] Seated(MatchSlot[] slots, int starts)
    {
        for (int k = 0; k < Math.Min(starts, slots.Length); k++)
            if (slots[k].Kind == SlotKind.Closed) slots[k] = slots[k] with { Kind = k == 0 ? SlotKind.LocalHuman : SlotKind.Computer };
        return slots;
    }

    /// <summary>
    /// The original editor's Start Positions tool, right button (<c>MapInfo::RemoveStartPosition</c> S 005294d0): the first start
    /// position on the cell is erased, the later ones move up a number. False when the cell is not a start position.
    /// <para>
    /// [original-bug] S 00674ed0: the original's erase (<c>Stl_VectorMapPos_EraseValue</c>) does not test "not found" and on a
    /// cell that is no start position shifts memory past the vector's end until the process ends; the remake does nothing there.
    /// </para>
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool RemoveStartPosition(MapPos cell)
    {
        Require();
        var list = StartPositions.ToList();
        int at = list.IndexOf(cell);
        if (at < 0) return false;
        list.RemoveAt(at);
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), list.ToArray(), Slots(), Slots()));
        return true;
    }

    /// <summary>
    /// Two start positions trade their numbers (players): the position of <paramref name="a"/> becomes player
    /// <paramref name="b"/>'s and the other way round; the players keep their colours. The remake's own (map-editor.md §4.3).
    /// False when either index is not a start position or both are the same.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SwapStartPositions(int a, int b)
    {
        Require();
        if (a == b || a < 0 || b < 0 || a >= StartPositions.Count || b >= StartPositions.Count) return false;
        var list = StartPositions.ToArray();
        (list[a], list[b]) = (list[b], list[a]);
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), list, Slots(), Slots()));
        return true;
    }

    /// <summary>
    /// A player slot's colour (MapInfo's colour index per slot, map-format.md §4.2); the slot that had the colour takes the
    /// slot's old one, so every player keeps a colour of their own. The remake's own (map-editor.md §4.3). False when nothing
    /// changes.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetPlayerColour(int slot, int colour)
    {
        Require();
        var before = Slots();
        if (slot < 0 || slot >= before.Length || before[slot].Colour == colour) return false;
        var after = Slots();
        int other = Array.FindIndex(before, s => s.Colour == colour);
        if (other >= 0) after[other] = after[other] with { Colour = before[slot].Colour };
        after[slot] = after[slot] with { Colour = colour };
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), StartPositions.ToArray(), before, after));
        return true;
    }

    /// <summary>
    /// The original's three computer levels (0 easy, 1 medium, 2 hard: <c>Game_CreatePlayersFromDescriptor</c> S 005abb60). The
    /// levels a slot can have are data since 0.3.1: <see cref="ComputerLevels"/>.
    /// </summary>
    [Obsolete("the levels are data: MapEditing.ComputerLevels (Sadk.Engine.Content.AiLevels.Of(registry)); removed in 0.4", DiagnosticId = "SADK0003")]
    public const int AiLevels = 3;

    /// <summary>
    /// The computer levels a slot can have (MapInfo's computer level per slot, map-format.md §4.2): the levels the match setups
    /// offer (<see cref="Sadk.Engine.Content.AiLevels"/>), the original's three (0 easy, 1 medium, 2 hard) and those of the mods.
    /// </summary>
    [ModApi(Since = "0.3")]
    public IReadOnlyList<AiLevel> ComputerLevels =>
        World.Registry is { } registry ? Sadk.Engine.Content.AiLevels.Of(registry) : [];

    /// <summary>
    /// A player slot's kind (MapInfo's controller per slot, map-format.md §4.2): which players a campaign map
    /// (<c>MapTypes.Campaign</c>) creates and how, and which rows a free game on the map starts closed or as computers
    /// (<c>FreeGamePanel::SetMap</c> S 005e8410, which makes slot 0 the local human and closes a human elsewhere). The remake's
    /// own editor control (map-editor.md §4.3). False when nothing changes.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetPlayerKind(int slot, SlotKind kind) =>
        Enum.IsDefined(kind) && ChangeSlot(slot, s => s with { Kind = kind });

    /// <summary>
    /// A player slot's computer level, one of <see cref="ComputerLevels"/> (MapInfo's per slot, map-format.md §4.2): the level of a
    /// computer on the map, the free game's default for the row (<c>SetMap</c> S 005e8410 keeps it). The remake's own editor
    /// control (map-editor.md §4.3). False when nothing changes or the level is none of them.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetPlayerAiLevel(int slot, int level) =>
        ComputerLevels.Any(l => l.Level == level) && ChangeSlot(slot, s => s with { AiLevel = level });

    /// <summary>
    /// A player slot's tribe (MapInfo's per slot, map-format.md §4.2): a tribe's id, or −1 for none. A campaign map's players have
    /// it (<c>Game_CreatePlayersFromDescriptor</c> S 005abb60); the original's free game takes every row's tribe from its tribe
    /// list instead (<c>SetMap</c> S 005e8410), the remake's free game takes the map's for a computer (map-editor.md §4.3). False
    /// when nothing changes, the id is no tribe, or the player has buildings on the map (<see cref="HasBuildings"/>), which are its
    /// tribe's.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetPlayerTribe(int slot, int tribe) =>
        (tribe == -1 || World.Registry is { } r && r.TryGetById(BaseKinds.Tribe, tribe, out _)) && !HasBuildings(slot)
        && ChangeSlot(slot, s => s with { Tribe = tribe });

    /// <summary>
    /// Whether the map fixes a player slot's tribe (<see cref="Map.FixedTribes"/>): nobody chooses another in the match setup.
    /// The remake's own (map-editor.md §6). False when nothing changes, or there is no such slot.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetTribeFixed(int slot, bool on)
    {
        Require();
        if (slot < 0 || slot >= PlayerSlots.Count || Map.Info.FixedTribeSlots.Contains(slot) == on) return false;
        Apply(new FixedTribeChange(Map.Info, slot, on));
        return true;
    }

    sealed class FixedTribeChange(Map.MapInfoState info, int slot, bool on) : IEditChange
    {
        public void Undo(World world) => info.FixTribe(slot, !on);

        public void Redo(World world) => info.FixTribe(slot, on);

        public long Bytes => 32;
    }

    bool ChangeSlot(int slot, Func<MatchSlot, MatchSlot> change)
    {
        Require();
        var before = Slots();
        if (slot < 0 || slot >= before.Length) return false;
        var after = Slots();
        after[slot] = change(before[slot]);
        if (after[slot] == before[slot]) return false;
        Apply(new StartsChange(Map.Info, StartPositions.ToArray(), StartPositions.ToArray(), before, after));
        return true;
    }

    MatchSlot[] Slots() => PlayerSlots.ToArray();

    void Apply(IEditChange change)
    {
        change.Redo(World);
        Note(change);
    }

    /// <summary>
    /// A change of the start positions and the player slots, before and after.
    /// </summary>
    sealed class StartsChange(Map.MapInfoState info, MapPos[] startsBefore, MapPos[] startsAfter, MatchSlot[] slotsBefore,
        MatchSlot[] slotsAfter) : IEditChange
    {
        public void Undo(World world) => Write(world, startsBefore, slotsBefore);

        public void Redo(World world) => Write(world, startsAfter, slotsAfter);

        void Write(World world, MapPos[] starts, MatchSlot[] slots)
        {
            info.SetStartPositions(starts);
            for (int k = 0; k < slots.Length; k++)
                if (info.Slots[k] != slots[k]) info.SetSlot(k, slots[k]);
            world.System<PlayerTable>().SeatForEditing();
        }

        public long Bytes => 64 + (startsBefore.Length + startsAfter.Length) * 8L + (slotsBefore.Length + slotsAfter.Length) * 48L;
    }
}
