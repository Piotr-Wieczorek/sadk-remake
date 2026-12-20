using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The player's serialisation (players-victory.md §7; save-format.md §3.3 item 2), all four forms in one place: the
/// save record in the original's stream order, the load, the checksum part (<c>Player::StoreChecksum</c> S 005be6e0)
/// and the state hash. Its settings objects are in their own Store files; the table's frame is PlayerTable.Store.cs.
/// </para>
/// </remarks>
public sealed partial class Player
{
    /// <summary>
    /// <c>ai::player::Player::Store</c> S 005be3c0 (players-victory.md §7): the tag <c>PlayerObject</c> v1; active; name; index,
    /// colour, kind, tribe id; priorities, distribution, military settings; the messages; the goods stock (only when active);
    /// the update phase; <c>Player ShipNames</c> v0 { u32 next name number }; team; 8 × { spotted, reached, contact cell }; the
    /// mobile stock; state.
    /// <para>
    /// The messages are the presentation's (sim-boundary.md §7): <paramref name="messages"/>, the list the save adapter hands
    /// over (<see cref="IMessageArchive"/>), else the list the player was loaded with (<see cref="LoadedMessages"/>, empty for a
    /// new game), written as <c>NPlayer::Messages::Store</c> S 005c1900 writes them (<see cref="SaveMessages"/>). The remake's own
    /// <see cref="NameIsKey"/> (bool) goes into the player's tail (<see cref="TailKind"/>, keyed by the index), then the building
    /// counts (<see cref="BuildingCounts"/>: count, per type in ascending id the type id, the finished and the unfinished count),
    /// then, only while the player has one or a lock, its relations other than <see cref="PlayerRelation.ByTeam"/> (count, per
    /// slot in ascending order the slot and the relation's number; <see cref="PlayerTable.RelationOf"/>), then, only while it
    /// has one, its locks (<see cref="PlayerTable.Locks"/>, <c>PlayerLocks.Save</c>), which the original's record does not keep.
    /// </para>
    /// </summary>
    public void Save(SaveWriter w, IReadOnlyList<SavedMessage>? messages = null) => WriteRecord(w, messages, checksum: false);

    /// <summary>
    /// The kind of a player's record tail (<see cref="RecordTails"/>), keyed by the player's index.
    /// </summary>
    public const string TailKind = "player";

    /// <summary>
    /// The record of <see cref="Save"/>, or with <paramref name="checksum"/> the fields <c>Player::StoreChecksum</c> S 005be6e0
    /// writes of it in the same order: active, name, kind, the messages, the update phase, the ship names, the contact cells,
    /// the mobile stock and the remake's <see cref="NameIsKey"/> left out; the settings objects and the stock through their
    /// own Store, as the original calls them.
    /// [decision: closed — the save and checksum format of the player's record]
    /// </summary>
    void WriteRecord(SaveWriter w, IReadOnlyList<SavedMessage>? messages, bool checksum)
    {
        if (!checksum)
        {
            w.Section("PlayerObject", 1);
            w.Bool(Active);
            w.String(Name);
        }
        w.Int32(Index);
        w.Int32(ColorIndex);
        if (!checksum) w.Int32((int)Kind);
        w.Int32(TribeId);
        Priorities.Save(w);
        Arrangement.Save(w);
        Military.Save(w);
        if (!checksum) SaveMessages(w, messages ?? loadedMessages);
        if (Active) Stock.Save(w);
        if (!checksum)
        {
            w.Int32(UpdatePhase);
            w.Section("Player ShipNames", 0);
            w.UInt32(ShipNameIndex);
        }
        w.Int32(Team);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            w.Bool(spotted[i]);
            w.Bool(reached[i]);
            if (!checksum) w.Cell(reachedPos[i]);
        }
        if (!checksum) MobileStock.Save(w);
        w.Int32(State);
        if (checksum) return;
        // the remake's own fields, in the player's tail
        var tail = w.Tail(TailKind, Index);
        tail.Bool(NameIsKey);
        if (w.Tails is null) return;
        tail.Count(BuildingCounts.Count);
        foreach (var (type, (finished, unfinished)) in BuildingCounts)
        {
            tail.Int32(type);
            tail.Int32(finished);
            tail.Int32(unfinished);
        }
        // the relations table's row, only while the player has a relation other than by team (a match of the base game has none)
        // or a lock follows
        int set = SetRelations();
        bool locked = table?.HeldLocks is { } held && held.Holds(Index);
        if (set == 0 && !locked) return;
        tail.Count(set);
        for (int i = 0; i < relations.Length; i++)
        {
            if (relations[i] == PlayerRelation.ByTeam) continue;
            tail.Int32(i);
            tail.Int32(relations[i].Value);
        }
        // the lock maps, only while the player has a lock
        if (locked) table!.Locks.Save(Index, tail);
    }

    // how many slots the player has a relation to other than by team
    int SetRelations()
    {
        int n = 0;
        foreach (var r in relations)
            if (r != PlayerRelation.ByTeam) n++;
        return n;
    }

    /// <summary>
    /// <c>ai::player::Player::Load</c> S 005be500 into a player in its constructor state (<see cref="ResetForLoad"/>): the same
    /// fields; the tribe is resolved from its id only when the player is active; both stocks are read only when it is active;
    /// <c>state</c> from version 1 (older: 2). The messages are read into <see cref="LoadedMessages"/> without the letters
    /// (type 8, S 005c2520), for the presentation (<see cref="MessagesLoaded"/>) and the next save.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int v = r.Section("PlayerObject", 0, 1);
        ResetForLoad();
        Active = r.Bool();
        Name = r.String();
        Index = r.Int32();
        ColorIndex = r.Int32();
        int kind = r.Int32();
        if (kind is < 0 or > 3) throw r.Fail($"a player of kind {kind}");
        // a network match's save on another player's machine: that player's seats (SaveGame.Seats)
        Kind = load.Save.SeatOf(Index, (SlotKind)kind);
        TribeId = r.Int32();
        if (Active && TribeId != -1)
        {
            if (load.Registry.TryGetById(BaseKinds.Tribe, TribeId, out var tribe)) Tribe = tribe;
            else load.Warn($"player {Index}: the tribe {(uint)TribeId:x8} is not in the registry");
        }
        Priorities.Load(r);
        Arrangement.Load(r);
        Military.Load(r);
        LoadMessages(r);
        if (Active) Stock.Load(r, load);
        UpdatePhase = r.Int32();
        r.Section("Player ShipNames", 0);
        ShipNameIndex = r.UInt32();
        Team = r.Int32();
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            spotted[i] = r.Bool();
            reached[i] = r.Bool();
            reachedPos[i] = r.Cell();
        }
        if (Active) MobileStock.Load(r, load);
        State = v >= 1 ? r.Int32() : 2;
        // the remake's own field, in the player's tail; the original's record ends with state
        if (r.Tail(TailKind, Index) is not { } tail) return;
        NameIsKey = tail.Bool();
        // the building counts, in a tail since they were saved (a tail before them ends here)
        if (r.Tails is null || tail.AtEnd) return;
        for (int n = tail.Count(12); n > 0; n--)
        {
            int type = tail.Int32();
            BuildingCounts[type] = (tail.Int32(), tail.Int32());
        }
        // the relations table's row, written only while one is set
        if (tail.AtEnd) return;
        for (int n = tail.Count(8); n > 0; n--)
        {
            int other = tail.Int32();
            if (!PlayerTable.IsSlot(other)) throw r.Fail($"player {Index}: a relation to slot {other}");
            relations[other] = new PlayerRelation(tail.Int32());
        }
        // the lock maps, written only while the player has a lock (a save from before has none)
        if (tail.AtEnd || table is null) return;
        table.Locks.Load(Index, tail);
    }

    /// <summary>
    /// The message list the player was loaded with (letters left out), the list a save writes for a player whose messages no
    /// presentation keeps; empty for a new game. Presentation state carried through: no tick reads it, the checksum and the
    /// state hash leave it out.
    /// </summary>
    public IReadOnlyList<SavedMessage> LoadedMessages => loadedMessages;

    List<SavedMessage> loadedMessages = new();

    const string CoreUniqueTag = "uniqueId";   // g_LogCategory_Uniqueid, set up by S 007cd7d0

    /// <summary>
    /// <c>NPlayer::Messages::Store</c> S 005c1900: <c>Messages</c> v0, the count, then each message's <c>NPlayer::Message::Store</c>
    /// S 005c0300: <c>Message</c> v2 { float time left, cell, text, second text, u32 type, u32 read, unique id, argument }.
    /// [decision: closed — the save format of the messages]
    /// </summary>
    static void SaveMessages(SaveWriter w, IReadOnlyList<SavedMessage> messages)
    {
        w.Section("Messages", 0);
        w.Count(messages.Count);
        foreach (var m in messages)
        {
            w.Section("Message", 2);
            w.Single(m.TimeRemaining);
            w.Cell(m.Cell);
            w.String(m.Key);
            w.String(m.Key2);
            w.Int32(m.Type);
            w.Int32(m.Read ? 1 : 0);
            w.Section(CoreUniqueTag, 0);                                // NCore::Unique::Serialize S 00780cb0
            w.Int64(m.Id);
            w.String(m.Arg);
        }
    }

    /// <summary>
    /// <c>NPlayer::Messages::Load</c> S 005c2520: the list cleared, <c>Messages</c> v0, the count, each <c>NPlayer::Message::Load</c>
    /// S 005c03b0 (<c>Message</c> v2 as <see cref="SaveMessages"/> writes it; players-victory.md §7 item 7); a message of type 8
    /// (a letter) is read and not listed. The message's id is an <c>NCore::Unique</c> (tag <c>uniqueId</c> v0, then the 64-bit
    /// id; <c>NCore::Unique::Deserialize</c> S 00780ce0), not the logic part's <c>logic UniqueId</c>; a remake save written
    /// before that was known carries the latter and is still read. The original's older versions of <c>Message</c> (v0
    /// without the argument, v1 with the logic unique id) are not accepted: the remake reads only saves of the shipped
    /// version.
    /// [decision: closed — the save format of the messages]
    /// </summary>
    void LoadMessages(SaveReader r)
    {
        loadedMessages = new List<SavedMessage>();
        r.Section("Messages", 0);
        int n = r.Count(16);
        for (int i = 0; i < n; i++)
        {
            r.Section("Message", 2);
            float time = r.Single();
            var cell = r.Cell();
            string key = r.String(), key2 = r.String();
            int type = r.Int32();
            bool read = r.Int32() != 0;
            long id;
            if (r.AtSection(CoreUniqueTag)) { r.Section(CoreUniqueTag, 0); id = r.Int64(); }
            else id = r.Unique().Value;
            string arg = r.String();
            if (type != SavedMessage.LetterType) loadedMessages.Add(new SavedMessage(time, cell, key, key2, type, read, id, arg));
        }
    }

    /// <summary>
    /// Every field back to <c>Player::ctor</c> S 005bfed0's values (index −1, colour 0, kind 0, name "?", state 2, inactive, no
    /// tribe, no team, the military defaults, empty stocks and lists, no relations): the original's load reads into a table
    /// whose players were constructed for the match and reset (<c>RemoveAllPlayers</c>). The building counts are emptied too: the
    /// load reads them from the player's tail (<see cref="BuildingCounts"/>).
    /// [decision: closed — a step of the table's load]
    /// </summary>
    internal void ResetForLoad()
    {
        Reset();
        BuildingCounts.Clear();
        Index = -1;
        ColorIndex = 0;
        Kind = SlotKind.Closed;
        Name = "?";
        NameIsKey = false;
        TribeId = -1;
        Tribe = null;
        Military.Reset();
        UpdatePhase = 0;
        ShipNameIndex = 0;
        Team = -1;
        State = 2;
        Array.Clear(spotted);
        Array.Clear(reached);
        Array.Fill(reachedPos, MapPos.None);
        Array.Clear(relations);
        loadedMessages = new List<SavedMessage>();
    }

    /// <summary>
    /// <c>Player::StoreChecksum</c> S 005be6e0 (logic-core.md §3.6): index, colour, tribe, priorities, distribution, military,
    /// the stock (active only), team, 8 × (spotted, reached), state; the record of <see cref="WriteRecord"/> in the checksum's
    /// form, hashed untagged (<see cref="ChecksumWriter.Record{T}"/>).
    /// </summary>
    public void WriteChecksum(ChecksumWriter w) => w.Record(this, static (s, p) => p.WriteRecord(s, null, checksum: true));

    /// <summary>
    /// The checksum's fields and those it leaves out.
    /// </summary>
    public void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        w.String(Name);
        w.Bool(NameIsKey);
        // the kind as every machine sees it (the local and the remote human alike), so peers' state hashes compare
        w.Int32((int)Kind.Shared());
        w.Int32(UpdatePhase);
        w.UInt32(ShipNameIndex);
        foreach (var p in reachedPos) { w.Int32(p.X); w.Int32(p.Y); }
        w.Record(MobileStock, static (s, stock) => stock.Save(s));
        // the stocks' running totals, which no record writes (a load rebuilds them, Stock::Load S 00539fa0)
        w.Int32(Stock.TotalUnits);
        w.Int32(MobileStock.TotalUnits);
        // the relations table's row, only while one is set (a match of the base game hashes as before the table existed)
        if (SetRelations() != 0)
            foreach (var rel in relations) w.Int32(rel.Value);
        // the lock maps, only while the player has a lock
        if (table?.HeldLocks is { } held && held.Holds(Index)) held.WriteState(Index, w);
    }
}
