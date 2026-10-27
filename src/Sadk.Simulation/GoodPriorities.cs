using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The transport priority of each good (<c>NPlayer::GoodPriorities</c>, players-victory.md §2.6): a list of
/// <c>{good, rank}</c>, by default every good of the tribe that is not a settler, with the rank its good property gives the
/// tribe (<c>gp_setTransportPriority</c>).
/// </summary>
public sealed partial class GoodPriorities
{
    readonly List<(int Good, int Rank)> entries = new();

    public bool Initialized { get; private set; }

    public IReadOnlyList<(int Good, int Rank)> Entries => entries;

    /// <summary>
    /// The rank of a good, 0 when it is not listed (<c>GetRankOfGood</c>).
    /// </summary>
    public int RankOf(int good)
    {
        foreach (var e in entries)
            if (e.Good == good) return e.Rank;
        return 0;
    }

    /// <summary>
    /// <c>InitFromGoodTable</c> S 005c2bf0: the tribe's goods (<c>tp_addGood</c> order) whose type is not <c>Settler</c>; a
    /// player without a tribe gets none; the list is initialised either way. A good the tribe has no rank for is listed with
    /// rank 0 and reported ([deviation: crash] S 005c2bf0: the original looks the key up unchecked). The original appends to
    /// the list; its two callers run it on an empty one (<c>HandleResetGoodPriorities</c> S 007828d0 clears it first,
    /// <c>Player::Init</c> S 005bea90 runs on players the set-up has just reset with <c>Player::Reset</c> S 005bea50), so
    /// this one empties it itself.
    /// </summary>
    public void InitFromGoodTable(TribeDef? tribe, Action<string> warn)
    {
        entries.Clear();
        Initialized = true;
        if (tribe is null) return;
        foreach (var r in tribe.Goods)
        {
            if (r.Entry?.Definition is not GoodDef good || good.Type == GoodType.Settler) continue;
            int id = r.Entry.Id;
            if (!good.TransportPriority.TryGetValue(tribe, out int rank))
            {
                warn($"the good {r.Entry.Key} has no transport priority for the tribe {tribe.Name}: rank 0");
                rank = 0;
            }
            entries.Add((id, rank));
        }
    }

    /// <summary>
    /// <c>NPlayer::GoodPriorities::Clear</c> S 005c28f0: no entries, not initialised.
    /// </summary>
    public void Reset()
    {
        entries.Clear();
        Initialized = false;
    }

    /// <summary>
    /// <c>NPlayer::GoodPriorities::SetPriorities</c> S 005c2b50 (command <c>0x20021</c>): the list becomes a copy of
    /// <c>list</c> as it is, unknown goods, duplicates and any ranks included (a vector assignment,
    /// <c>Stl_VectorPair8_Assign</c> S 005c2940); the initialised flag stays.
    /// </summary>
    public void Replace(IReadOnlyList<GoodRank> list)
    {
        entries.Clear();
        foreach (var e in list) entries.Add((e.Good, e.Rank));
    }
}
