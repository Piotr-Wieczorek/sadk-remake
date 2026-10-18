using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The records of a player in the save's logic part (players-victory.md §7; save-format.md §3.3 item 2): the player object and
// its settings objects, in the original's stream order. The table's frame is PlayerTable.Save.cs.

public sealed partial class MilitarySettings
{
    /// <summary>
    /// <c>NPlayer::Military::Store</c> S 005c09d0: the tag <c>Player Military</c> v2, the three tier factors (float), the eight
    /// "ignore distance" flags (each a 4-byte bool of the stream), the defence share (float).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Player Military", 2);
        w.Single(FarFactor);
        w.Single(MediumFactor);
        w.Single(NearFactor);
        foreach (var f in ignoreDistance) w.Bool(f);
        w.Single(DefenseFactor);
    }

    /// <summary>
    /// <c>NPlayer::Military::Load</c> S 005c0a40: the flags only from version 1, the defence share only from version 2; what an
    /// older version lacks keeps the defaults (<see cref="Reset"/>).
    /// </summary>
    public void Load(SaveReader r)
    {
        int v = r.Section("Player Military", 0, 1, 2);
        Reset();
        FarFactor = r.Single();
        MediumFactor = r.Single();
        NearFactor = r.Single();
        if (v >= 1)
            for (int i = 0; i < ignoreDistance.Length; i++) ignoreDistance[i] = r.Bool();
        if (v >= 2) DefenseFactor = r.Single();
    }
}

public sealed partial class GoodStock
{
    /// <summary>
    /// The player's stock as the original's <c>NLogic::Stock</c> record (<c>Stock::Store</c> S 00539850, logic-core.md §7): the
    /// tag <c>Stock</c> v1, the load flag, the entry count, each good id and count in ascending id order. The remake's player
    /// stock has no load flag and writes 0; the original's <c>Player::Load</c> S 005be500 sets the flag of both player stocks
    /// before it reads them, so a save the original writes after a load carries 1 there (no reader depends on it).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Stock", 1);
        w.Bool(false);
        w.Count(goods.Count);
        foreach (var (good, n) in goods)
        {
            w.Int32(good);
            w.Int32(n);
        }
    }

    /// <summary>
    /// <c>Stock::Load</c> S 00539fa0 into an emptied stock: the units are added one by one, so <see cref="TotalUnits"/> is the
    /// sum of the counts. Version 0 carried one more u32 (discarded). A good the remake wrote by its key (a mod's good without
    /// an original id) cannot be held by the player's stock, which counts by original id: it is reported and skipped.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int v = r.Section("Stock", 0, 1);
        goods.Clear();
        TotalUnits = 0;
        ChangeStamp = 0;
        r.Bool();
        if (v < 1) r.UInt32();
        int n = r.Count(8);
        for (int i = 0; i < n; i++)
        {
            int good = r.EntryId(out string? key);
            int count = r.Int32();
            if (key is not null) load.Warn($"a player stock holds the good '{key}', which has no original id: skipped");
            else Add(good, count);
        }
    }
}

public sealed partial class GoodPriorities
{
    /// <summary>
    /// <c>NPlayer::GoodPriorities::Store</c>: the tag <c>Good Priorities</c> v1, the initialised bool, the count, each entry as
    /// <c>Good Priority</c> v0 { good id, rank } in list order (players-victory.md §7 item 4).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Good Priorities", 1);
        w.Bool(Initialized);
        w.Count(entries.Count);
        foreach (var (good, rank) in entries)
        {
            w.Section("Good Priority", 0);
            w.Int32(good);
            w.Int32(rank);
        }
    }

    /// <summary>
    /// The load of the same: the list replaced in file order (unknown goods and duplicates included, as a command could have
    /// left them).
    /// </summary>
    public void Load(SaveReader r)
    {
        r.Section("Good Priorities", 1);
        entries.Clear();
        Initialized = r.Bool();
        int n = r.Count(20);
        for (int i = 0; i < n; i++)
        {
            r.Section("Good Priority", 0);
            int good = r.Int32();
            entries.Add((good, r.Int32()));
        }
    }
}

public sealed partial class GoodArrangement
{
    /// <summary>
    /// <c>NPlayer::GoodArrangement::Store</c>: the tag <c>Good Arrangement</c> v4, the initialised bool, the group count, then
    /// per group <c>Player GoodArrangementGroup</c> v0 { bool initialised, <c>Player ArrangementBase</c> v0 { count, each entry
    /// as <c>Player ArrangementObject</c> v0 { float weight, float accumulator, i32 building type } (S 005c2e20) }, i32 group
    /// id }. The entries' <c>used</c> byte is not written; it is 0 between two ticks anyway (the transport sets and clears it
    /// within one selection).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Good Arrangement", 4);
        w.Bool(Initialized);
        w.Count(groups.Count);
        foreach (var g in groups)
        {
            w.Section("Player GoodArrangementGroup", 0);
            w.Bool(g.Initialized);
            w.Section("Player ArrangementBase", 0);
            w.Count(g.Entries.Count);
            foreach (var e in g.Entries)
            {
                w.Section("Player ArrangementObject", 0);
                w.Single(e.Weight);
                w.Single(e.Accumulator);
                w.Int32(e.BuildingType);
            }
            w.Int32(g.GroupId);
        }
    }

    /// <summary>
    /// The load of the same: the groups in file order; each entry appended as <c>ArrangementBase::Load</c> S 005c3930 appends
    /// it, with <c>used</c> 0. A version below 4 (the original discards it and rebuilds the defaults) is not read.
    /// </summary>
    public void Load(SaveReader r)
    {
        r.Section("Good Arrangement", 4);
        groups.Clear();
        Initialized = r.Bool();
        int n = r.Count(24);
        for (int i = 0; i < n; i++)
        {
            r.Section("Player GoodArrangementGroup", 0);
            bool initialized = r.Bool();
            r.Section("Player ArrangementBase", 0);
            int m = r.Count(24);
            var entries = new List<ArrangementEntry>(m);
            for (int j = 0; j < m; j++)
            {
                r.Section("Player ArrangementObject", 0);
                float weight = r.Single();
                float accumulator = r.Single();
                entries.Add(new ArrangementEntry { Weight = weight, Accumulator = accumulator, BuildingType = r.Int32() });
            }
            var g = new ArrangementGroup { GroupId = r.Int32(), Initialized = initialized };
            g.Entries.AddRange(entries);
            groups.Add(g);
        }
    }
}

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
    /// new game), written as <c>NPlayer::Messages::Store</c> S 005c1900 writes them (<see cref="SaveMessages"/>). After
    /// <c>state</c> the remake appends its own <see cref="NameIsKey"/> (bool).
    /// </para>
    /// </summary>
    public void Save(SaveWriter w, IReadOnlyList<SavedMessage>? messages = null)
    {
        w.Section("PlayerObject", 1);
        w.Bool(Active);
        w.String(Name);
        w.Int32(Index);
        w.Int32(ColorIndex);
        w.Int32((int)Kind);
        w.Int32(TribeId);
        Priorities.Save(w);
        Arrangement.Save(w);
        Military.Save(w);
        SaveMessages(w, messages ?? loadedMessages);
        if (Active) Stock.Save(w);
        w.Int32(UpdatePhase);
        w.Section("Player ShipNames", 0);
        w.UInt32(ShipNameIndex);
        w.Int32(Team);
        for (int i = 0; i < PlayerTable.SlotCount; i++)
        {
            w.Bool(spotted[i]);
            w.Bool(reached[i]);
            w.Cell(reachedPos[i]);
        }
        MobileStock.Save(w);
        w.Int32(State);
        w.Bool(NameIsKey);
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
        Kind = (SlotKind)kind;
        TribeId = r.Int32();
        if (Active && TribeId != -1)
        {
            if (load.Registry.TryGetByOriginalId(BaseKinds.Tribe, TribeId, out var tribe)) Tribe = tribe;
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
        NameIsKey = r.Bool();
    }

    /// <summary>
    /// The message list the player was loaded with (letters left out), the list a save writes for a player whose messages no
    /// presentation keeps; empty for a new game. Presentation state carried through: no tick reads it, the checksum and the
    /// state hash leave it out.
    /// </summary>
    public IReadOnlyList<SavedMessage> LoadedMessages => loadedMessages;

    List<SavedMessage> loadedMessages = new();

    /// <summary>
    /// <c>NPlayer::Messages::Store</c> S 005c1900: <c>Messages</c> v0, the count, then each message's <c>NPlayer::Message::Store</c>
    /// S 005c0300: <c>Message</c> v2 { float time left, cell, text, second text, u32 type, u32 read, unique id, argument }.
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
            w.Unique(m.Id);
            w.String(m.Arg);
        }
    }

    /// <summary>
    /// <c>NPlayer::Messages::Load</c> S 005c2520: the list cleared, <c>Messages</c> v0, the count, each <c>NPlayer::Message::Load</c>
    /// S 005c03b0 (<c>Message</c> v2 as <see cref="SaveMessages"/> writes it; players-victory.md §7 item 7); a message of type 8
    /// (a letter) is read and not listed. The original's older versions of <c>Message</c> (v0 without the argument, v1 with
    /// the logic unique id) are not accepted: the remake reads only saves of the shipped version.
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
            long id = r.Unique().Value;
            string arg = r.String();
            if (type != SavedMessage.LetterType) loadedMessages.Add(new SavedMessage(time, cell, key, key2, type, read, id, arg));
        }
    }

    /// <summary>
    /// Every field back to <c>Player::ctor</c> S 005bfed0's values (index −1, colour 0, kind 0, name "?", state 2, inactive, no
    /// tribe, no team, the military defaults, empty stocks and lists, no relations): the original's load reads into a table
    /// whose players were constructed for the match and reset (<c>RemoveAllPlayers</c>). The building counts stay empty: the
    /// original does not save them, and the player's update refills them in its next phase 1, at most 22 ticks after the load
    /// (players-victory.md §7); until then a reader sees none, as in the original (the simulation has no reader and the state
    /// hash leaves them out).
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
        loadedMessages = new List<SavedMessage>();
    }
}
