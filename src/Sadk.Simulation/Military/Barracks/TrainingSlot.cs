using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Military.Barracks;

/// <summary>
/// One training slot of a barracks (<c>ai::village::SoldierTrainingSlot</c>, 0x10 bytes, military.md §2.5): whether it is
/// switched on (+0x04), the soldier good it trains (+0x08, the level-0 soldier of its kind for the owner's tribe at
/// placement) and whether a cycle of it runs (+0x0c). The constructor S 00569c50 makes it off with no good;
/// <c>SetGoodIdAndEnable</c> S 00569c70 then gives it its good and switches it on.
/// </summary>
public sealed class TrainingSlot
{
    /// <summary>
    /// +0x04: switched on (command 0x20018 toggles it).
    /// </summary>
    public bool Enabled { get; internal set; }

    /// <summary>
    /// +0x08: the soldier good; null where the original holds −1 (no level-0 soldier of the kind for the tribe).
    /// </summary>
    public RegistryEntry? Good { get; internal set; }

    /// <summary>
    /// +0x0c: a cycle of this slot runs (set by the start, cleared by the finish).
    /// </summary>
    public bool Running { get; internal set; }

    /// <summary>
    /// <c>SoldierTrainingSlot::GetCostList</c> S 00569c90: the good's <c>gp_addCost</c> list (weapon and drink, and the like);
    /// empty without a good ([deviation: crash] S 00569c90: the original looks −1 up unchecked).
    /// </summary>
    public IReadOnlyList<GoodAmount> Costs => Good?.Definition is GoodDef g ? g.Costs : GoodLists.Empty;

    /// <summary>
    /// <c>VillageSoldierTrainingSlot_CanStart</c> S 00569cb0: switched on, the input stock holds the whole cost list
    /// (<c>Stock::HasAll</c>) and the good is not locked for the owner (<c>Player::IsLocked(3, good)</c>;
    /// <see cref="SoldierTraining.IsJobLocked"/>, a [TODO]: nothing is locked). A slot without a good never starts.
    /// </summary>
    public bool CanStart(Stock input) => Enabled && Good is not null && input.HasAll(Costs) && !SoldierTraining.IsJobLocked(Good);

    /// <summary>
    /// <c>VillageSoldierTrainingSlot_Start</c> S 00569d50: the cost list leaves the input stock (<c>Stock::RemoveList</c>) and
    /// is requested again at once (<c>NeedGoods::AddRequests</c>), then the slot runs.
    /// </summary>
    internal void Start(Stock input, Village.Kernels.IWareRequests requests)
    {
        var costs = Costs;
        input.RemoveList(costs);
        foreach (var entry in costs)
            if (GoodLists.GoodOf(entry) is { } good)
                for (int i = 0; i < entry.Amount; i++) requests.AddRequest(good);
        Running = true;
    }

    /// <summary>
    /// <c>VillageSoldierTrainingSlot_Finish</c> S 00569d10: one unit of the soldier good into the output stock
    /// (<c>Stock::AddOne</c>), the owner's statistics told (<c>Statistics::AddGoodAmount(owner, good, 1)</c>), the slot stops.
    /// </summary>
    internal void Finish(Stock output, Action<RegistryEntry> produced)
    {
        if (Good is { } good)
        {
            output.AddOne(good);
            produced(good);
        }
        Running = false;
    }

    /// <summary>
    /// <c>SoldierTrainingSlot::Store</c> S 00569db0 (<c>VillageTraining</c> v0): enabled, the good, running.
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("VillageTraining", 0);
        w.Bool(Enabled);
        w.Entry(Good);
        w.Bool(Running);
    }

    /// <summary>
    /// The load of <see cref="Save"/>.
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("VillageTraining", 0);
        Enabled = r.Bool();
        Good = r.Entry(BaseKinds.Good);
        Running = r.Bool();
    }

    /// <summary>
    /// The slot's part of <c>"VillageCasern"</c> (S 00566a90) in the checksum: enabled, the good id, running.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Bool(Enabled);
        if (Good is { } good) GoodOrder.WriteId(w, good);
        else w.Int32(-1);
        w.Bool(Running);
    }
}
