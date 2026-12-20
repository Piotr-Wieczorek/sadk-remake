using Sadk.Engine.Simulation;

namespace Core.Game.Net;

/// <summary>
/// The reference containers the street net's records share (save-format.md §2.1): each is a tag, a u32 count and one
/// reference (<c>logic UniqueId</c>) per element, in vector order; in the checksum the count and the ids.
/// </summary>
internal static class StreetNetSaveRecords
{
    /// <summary>
    /// <c>NLogic::ReferencesSettler::Store</c> S 0053d8c0: the tag <c>Settlers Container</c> v0.
    /// [decision: closed — the save format of the net's records]
    /// </summary>
    public static void SettlerRefs(SaveWriter w, IReadOnlyCollection<EntityId> ids) => Refs(w, "Settlers Container", ids);

    /// <summary>
    /// <c>NVillage::OrderContainer::Store</c> S 0055ba50: the tag <c>Order Container</c> v0.
    /// [decision: closed — the save format of the net's records]
    /// </summary>
    public static void OrderRefs(SaveWriter w, IReadOnlyCollection<EntityId> ids) => Refs(w, "Order Container", ids);

    public static void ReadSettlerRefs(SaveReader r, List<EntityId> into) => ReadRefs(r, "Settlers Container", into);

    public static void ReadOrderRefs(SaveReader r, List<EntityId> into) => ReadRefs(r, "Order Container", into);

    static void Refs(SaveWriter w, string tag, IReadOnlyCollection<EntityId> ids)
    {
        w.Section(tag, 0);
        w.Count(ids.Count);
        // a list walked as a list: its enumerator is a struct, the interface's an object (the state hash writes these records)
        if (ids is List<EntityId> list)
            foreach (var id in list) w.Unique(id);
        else
            foreach (var id in ids) w.Unique(id);
    }

    /// <summary>
    /// A reference container in the checksum (the tag left out): the i32 count and each reference's id.
    /// </summary>
    public static void Refs(ChecksumWriter w, List<EntityId> ids)
    {
        w.Int32(ids.Count);
        foreach (var id in ids) w.Int64(id.Value);
    }

    static void ReadRefs(SaveReader r, string tag, List<EntityId> into)
    {
        r.Section(tag, 0);
        into.Clear();
        int n = r.Count(20);
        for (int i = 0; i < n; i++) into.Add(r.Unique());
    }
}
