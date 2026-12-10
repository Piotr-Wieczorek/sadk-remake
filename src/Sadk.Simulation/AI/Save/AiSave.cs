using Core.Game.AI.Construction;
using Core.Game.AI.Needs;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Save;

/// <summary>
/// The value types of the AI's save records (ai-player.md §7, "Encodings of the shared value types"): an AI grid position
/// (<c>CellPosition</c>, <c>LowResPosition</c>, <c>ResourcePosition</c>, <c>LowResResourcePosition</c>: two ints without a tag,
/// <c>Store</c> S 00582400, <c>Load</c> S 00589a70), a reference (the target's <c>NLogic::Unique</c>, 20 bytes, −1 for none;
/// <c>ReferenceCell::Load</c> S 0059d3c0), the reference lists (<c>Ai ReferncesBuilding</c> S 005a7130, <c>Ai ReferncesNeed</c>
/// S 0059fde0, <c>Ai ReferncesHarbor</c> S 005a75c0, <c>Ai ReferncesProduction</c> S 005a79d0: the tag v0, the u32 count, the
/// references), the <c>ConstructionOrder</c> (S 005a1690), the <c>ExpansionTarget</c> (S 005a0180) and the
/// <c>MinMaxCellIterator</c> (S 005a7df0).
/// </summary>
public static class AiSave
{
    public const string ReferencesBuilding = "Ai ReferncesBuilding";
    public const string ReferencesNeed = "Ai ReferncesNeed";
    public const string ReferencesHarbor = "Ai ReferncesHarbor";
    public const string ReferencesProduction = "Ai ReferncesProduction";

    public static void Grid(SaveWriter w, GridPos p)
    {
        w.Int32(p.X);
        w.Int32(p.Y);
    }

    public static GridPos Grid(SaveReader r) => new(r.Int32(), r.Int32());

    /// <summary>
    /// A reference: the Unique of the target, −1 for none.
    /// </summary>
    public static void Ref(SaveWriter w, EntityId? id) => w.Unique(id ?? EntityId.None);

    /// <summary>
    /// A reference list: the tag v0, the u32 count, then the reference (<paramref name="id"/>) of each object in list order.
    /// Written straight from the objects' list without a copy of the ids, since the checksum writes these lists at every net
    /// tick; a selector that captures nothing (<c>static b =&gt; b.Id</c>) allocates nothing either.
    /// </summary>
    public static void Refs<T>(SaveWriter w, string tag, List<T> items, Func<T, EntityId> id)
    {
        w.Section(tag, 0);
        w.Count(items.Count);
        foreach (var item in items) w.Unique(id(item));
    }

    public static List<EntityId> Refs(SaveReader r, string tag)
    {
        r.Section(tag, 0);
        int n = r.Count(20);
        var list = new List<EntityId>(n);
        for (int i = 0; i < n; i++) list.Add(r.Unique());
        return list;
    }

    /// <summary>
    /// <c>ConstructionOrder::Store</c> S 005a1690: the tag <c>Ai ConstructionOrder</c> v0; mode; the AI-cell position; the map
    /// position; the radius; the building type; the priority; the timestamp (float).
    /// </summary>
    public static void Order(SaveWriter w, ConstructionOrder o)
    {
        w.Section("Ai ConstructionOrder", 0);
        w.Int32(o.Mode);
        Grid(w, o.CellPos);
        w.Cell(o.Pos);
        w.Int32(o.Radius);
        w.Int32(o.BuildingType);
        w.Int32(o.Priority);
        w.Single(o.Timestamp);
    }

    /// <summary>
    /// <c>ConstructionOrder::Load</c> S 005a1710, the mirror of <see cref="Order(SaveWriter, ConstructionOrder)"/>.
    /// </summary>
    public static void Order(SaveReader r, ConstructionOrder o)
    {
        r.Section("Ai ConstructionOrder", 0);
        o.Mode = r.Int32();
        o.CellPos = Grid(r);
        o.Pos = r.Cell();
        o.Radius = r.Int32();
        o.BuildingType = r.Int32();
        o.Priority = r.Int32();
        o.Timestamp = r.Single();
    }

    /// <summary>
    /// <c>ExpansionTarget::Store</c> S 005a0180: the tag <c>Ai ExpansionTarget</c> v0; the kind; the map position; the time.
    /// </summary>
    public static void Target(SaveWriter w, ExpansionTarget t)
    {
        w.Section("Ai ExpansionTarget", 0);
        w.Int32(t.Kind);
        w.Cell(t.Pos);
        w.Single(t.Time);
    }

    /// <summary>
    /// <c>ExpansionTarget::Load</c> S 005a01d0.
    /// </summary>
    public static void Target(SaveReader r, ExpansionTarget t)
    {
        r.Section("Ai ExpansionTarget", 0);
        t.Kind = r.Int32();
        t.Pos = r.Cell();
        t.Time = r.Single();
    }

    /// <summary>
    /// <c>MinMaxCellIterator::Store</c> S 005a7df0: the tag <c>AI MinMaxCellIterator</c> v0; the current and the limit position.
    /// </summary>
    public static void Iterator(SaveWriter w, MinMaxCellIterator it)
    {
        w.Section("AI MinMaxCellIterator", 0);
        w.Int32(it.X);
        w.Int32(it.Y);
        w.Int32(it.LimitX);
        w.Int32(it.LimitY);
    }

    /// <summary>
    /// <c>MinMaxCellIterator::Load</c> S 005a7e30.
    /// </summary>
    public static void Iterator(SaveReader r, MinMaxCellIterator it)
    {
        r.Section("AI MinMaxCellIterator", 0);
        it.X = r.Int32();
        it.Y = r.Int32();
        it.Set(r.Int32(), r.Int32());
    }

    /// <summary>
    /// <c>NAI::Trigger::Store</c> S 005a7890: the tag <c>Ai Cell</c> v1 (a second section object with the cell's name, S 007c5d50);
    /// active; start time; value.
    /// </summary>
    public static void Trigger(SaveWriter w, AiTrigger t)
    {
        w.Section("Ai Cell", 1);
        w.Bool(t.Active);
        w.Single(t.StartTime);
        w.Single(t.Value);
    }

    /// <summary>
    /// <c>NAI::Trigger::Load</c> S 005a78e0: the value only from version 1 on, else 1.0.
    /// </summary>
    public static void Trigger(SaveReader r, AiTrigger t)
    {
        int v = r.Section("Ai Cell", 0, 1);
        t.Active = r.Bool();
        t.StartTime = r.Single();
        t.Value = v >= 1 ? r.Single() : 1.0f;
    }
}

/// <summary>
/// What a loading computer player collects (<c>NAI::Player::Load</c> S 00584320 and the post-load S 00582e10): the references read
/// as Uniques, resolved once every record of the player is read and the village's buildings and the street net's flags exist
/// (<see cref="ComputerPlayerSystem"/>'s relink), in the order they were read.
/// </summary>
public sealed class AiLoad
{
    readonly List<Action> links = new();

    public AiLoad(SaveLoad load) => Load = load;

    public SaveLoad Load { get; }

    /// <summary>
    /// A resolution to run at the relink.
    /// </summary>
    public void Link(Action link) => links.Add(link);

    internal void RunLinks()
    {
        foreach (var l in links) l();
        links.Clear();
    }

    /// <summary>
    /// A reference that names a record the player's save does not hold (a fault of the file: the original resolves it to null).
    /// </summary>
    public void Missing(string what, EntityId id)
    {
        if (id.Value != -1) Load.Warn($"computer player: {what} {id.Value} is not in the save");
    }
}
