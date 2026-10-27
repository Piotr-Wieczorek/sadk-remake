using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A goods-distribution group (<c>GoodArrangementGroup</c>): the group id (an input good's <c>gp_setArrangementGoodId</c>) and
/// the building types that consume it.
/// </summary>
public sealed class ArrangementGroup : IArrangementGroupView
{
    public int GroupId { get; init; }
    public bool Initialized { get; set; } = true;
    public List<ArrangementEntry> Entries { get; } = new();

    IReadOnlyList<IArrangementEntryView> IArrangementGroupView.Entries => Entries;

    /// <summary>
    /// <c>NPlayer::GoodArrangementGroup::ResetToDefaults</c> S 005c0d40 (command <c>0x20020</c>): every entry, in order, takes
    /// its building type's default weight (<c>bp_setArrangementValue</c>, <c>BuildingProperty+0xe4</c>) through
    /// <see cref="ArrangementEntry.SetWeight"/>; the accumulators stay. The entries come from the tribe's building types, so
    /// each type is in the registry (the original looks it up unchecked).
    /// </summary>
    public void ResetToDefaults(Sadk.Engine.Registry.Registry registry)
    {
        foreach (var e in Entries)
            if (registry.TryGetById(BaseKinds.Building, e.BuildingType, out var type) && type.Definition is BuildingDef b)
                e.SetWeight(b.Production.ArrangementValue);
    }

    /// <summary>
    /// <c>NPlayer::ArrangementBase::AddEntry</c> S 005c38a0: appends an entry of the building type with the weight, but
    /// <see cref="ArrangementEntry.MinWeight"/> unless <c>0.001 &lt;= weight</c> (so a NaN becomes 0.001), accumulator 0,
    /// not used.
    /// </summary>
    public ArrangementEntry AddEntry(int buildingType, float weight)
    {
        var e = new ArrangementEntry { BuildingType = buildingType, Weight = ArrangementEntry.MinWeight <= weight ? weight : ArrangementEntry.MinWeight };
        Entries.Add(e);
        return e;
    }

    /// <summary>
    /// <c>NPlayer::ArrangementBase::PickNext</c> S 005c30c0: every accumulator grows by its weight (float32, in list order);
    /// the first unused entry with the strictly largest accumulator (from −1.0), else the first entry, has its accumulator
    /// set to 0; its building type.
    /// </summary>
    public int PickNext()
    {
        foreach (var e in Entries) e.Accumulator = e.Weight + e.Accumulator;
        var best = Entries[0];
        float bestAccumulator = -1.0f;
        foreach (var e in Entries)
            if (!e.Used && bestAccumulator < e.Accumulator)
            {
                bestAccumulator = e.Accumulator;
                best = e;
            }
        best.Accumulator = 0f;
        return best.BuildingType;
    }
}
