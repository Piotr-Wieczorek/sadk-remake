using Core.Game.Settlers.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Settlers;

[SaveSection(SavePart.Logic, After = "core.game.village")]
public sealed partial class SettlerSystem : ISaveSection
{
    /// <summary>
    /// <c>NSettlers::System::Store</c> S 00654420 (settlers-jobs.md §7, save-format.md §3.3 item 4): the tag
    /// <c>SettlersSystem</c> v1, byte <c>flag64</c>, then the six lists in type order 0..5 (worker, constructor, carrier,
    /// soldier, specialist, NPC), each (<c>StoreSettlerVector</c> S 00654270) the u32 count and per settler the owner's index,
    /// the profession's property id and the settler's record (its store through vtable slot 3).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("SettlersSystem", 1);
        w.Bool(SetUp);
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            w.Count(list.Count);
            foreach (var s in list)
            {
                w.Int32(s.Player);
                w.Entry(s.Profession);
                s.SaveRecord(w);
            }
        }
    }

    /// <summary>
    /// <c>NSettlers::System::Load</c> S 00656430: clears the lists and the flag, reads the flag and the lists in type order;
    /// the NPC list only from version 1 on. Each settler is made for the load by its list's type (no new id, cell (0, 0)) and
    /// reads its record (a mod's settler: by the class its profession names, <see cref="ClassOf"/>); the lookup by id is filled as
    /// the settlers come.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        for (int t = 0; t < SettlerTypes.Count; t++)
            while (lists[t].Count > 0) lists.Remove(t, lists[t][^1]);
        byId.Clear();
        entered = EntityId.None;
        int v = r.Section("SettlersSystem", 0, 1);
        SetUp = r.Bool();
        int types = v >= 1 ? SettlerTypes.Count : SettlerTypes.Npc;
        var origin = new MapPos(0, 0);
        for (int t = 0; t < types; t++)
        {
            int n = r.Count(8);
            for (int i = 0; i < n; i++)
            {
                int player = r.Int32();
                var profession = r.Entry(BaseKinds.Good) ?? throw r.Fail("a settler without a profession");
                // the class by the list's type, as the original's ctor_ForLoad; a mod's class by the name its good gives
                var name = (profession.Definition as GoodDef) is { SettlerClass.Length: > 0 } named ? named.SettlerClass : SettlerClassNames.Of((SettlerType)t)!;
                var s = Make(ClassNamed(name), new SettlerInit(this, EntityId.None, player, profession, origin), (SettlerType)t);
                s.LoadRecord(r, load);
                if (!s.Id.IsValid || !byId.TryAdd(s.Id, s)) throw r.Fail($"a settler with the id {s.Id} twice or none");
                lists.Add(t, s);
            }
        }
    }

    /// <summary>
    /// The references into other systems (<c>Settler::PostLoad</c> S 00656840 resolves them by unique id).
    /// </summary>
    public void Relink(SaveLoad load)
    {
        foreach (var s in All) s.Relink(load);
    }

    /// <summary>
    /// <c>settlers->PostLoad</c> (save-format.md §3.6 step 5, after the village, the street net and the navy): what is not
    /// stored is set again (the dig reservations), then every settler is announced in list order
    /// (<see cref="Settler.AnnounceLoaded"/>), each with its render inputs (<see cref="AnnounceRenderInputs"/>).
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        // a save of the original: the movement's post-load sets what the remake's own saves carry in the settler's tail
        if (World.TryGetSystem<Core.Game.Net.StreetNetSystem>(out var net))
            foreach (var s in All)
                if (s.Movement.LoadedWithoutTail)
                    s.Movement.PostLoadOfOriginal(id => net.FlagById(new EntityId(id)) is { } flag ? Core.Game.Map.MapGrid.Of(flag.Cell) : null);
        foreach (var s in All) s.PostLoad(load);
        foreach (var s in All)
        {
            s.AnnounceLoaded();
            AnnounceRenderInputs(s);
            // the first collection compares every loaded settler (and so finds those that move)
            s.DrawnStateChanged();
        }
    }

    // ── checksum and state (settlers-jobs.md §7) ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>NSettlers::System::StoreUntagged</c> S 00654490: the six lists in type order 0..5, each
    /// (<c>StoreUntaggedSettlerVector</c> S 00654300) its count, then per settler the owner's index and the settler's
    /// <c>StoreUntagged</c>. <c>flag64</c> is not in it.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            w.UInt32((uint)list.Count);
            foreach (var s in list)
            {
                w.Int32(s.Player);
                s.WriteUntagged(w);
            }
        }
    }

    /// <summary>
    /// The whole state: <c>flag64</c>, then per list the count and per settler its owner and whole state.
    /// </summary>
    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(SetUp);
        for (int t = 0; t < SettlerTypes.Count; t++)
        {
            var list = lists[t];
            w.UInt32((uint)list.Count);
            foreach (var s in list)
            {
                w.Int32(s.Player);
                s.WriteState(w);
            }
        }
    }
}
