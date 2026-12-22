using Sadk.Engine.Simulation;
using Sadk.Presentation.Rendering;

namespace Core.Game.Rendering.Streets;

/// <summary>
/// The street layer's flag nodes without their drawing (<see cref="StreetLayer"/>): per cell where a land, upgraded or water
/// street ends, the streets ending there and the kind of its crossing, kind 0 (plain) or kind 1 (paved), by the original's rule
/// and the look setting <see cref="RenderSettings.StreetCrossings"/>. It follows the layer's input (<see cref="IStreetSink"/>):
/// <list type="bullet">
/// <item><description><see cref="Add"/>: the node on the first and the last cell, made by the first street ending there
/// (<c>StreetSet::AttachFlagNodes</c> S 0069eeb0; <c>RegisterCrossing</c> S 006c3160 runs before the street is attached, so a
/// new node is plain and an existing one keeps its kind); with <see cref="StreetCrossingMode.Paved"/> an upgraded street makes
/// both nodes kind 1 at once.</description></item>
/// <item><description><see cref="Upgrade"/>: both nodes of the street become kind 1 and stay so
/// (<c>StreetSet::PromoteStreetToKind1</c> S 0067f1a0).</description></item>
/// <item><description><see cref="Remove"/>: a node goes with its last street (<c>DetachFlagNodes</c> S 0069e880); one that
/// stays keeps its kind.</description></item>
/// <item><description><see cref="SetLook"/>: each node's kind again as a load gives it: kind 1 when promoted, or with paved
/// crossings when one of its streets is upgraded.</description></item>
/// </list>
/// So a load, which adds every street with its type and upgrades none, shows plain crossings with the original's look and paved
/// ones where an upgraded street ends with the paved look. Godot-free, so the rule is tested without the engine.
/// </summary>
public sealed class FlagNodes
{
    /// <summary>
    /// One flag node.
    /// </summary>
    public sealed class Node
    {
        internal readonly List<long> streets = new();

        /// <summary>
        /// The streets that end here, in the order they came (a street whose two ends are this cell twice).
        /// </summary>
        public IReadOnlyList<long> Streets => streets;

        /// <summary>
        /// Whether its crossing is drawn as kind 1 (paved).
        /// </summary>
        public bool Kind1 { get; internal set; }

        /// <summary>
        /// Whether one of its streets was upgraded while it existed (the original's kind 1).
        /// </summary>
        public bool Promoted { get; internal set; }
    }

    readonly Dictionary<MapPos, Node> nodes = new();
    // each street's end cells and whether it is upgraded
    readonly Dictionary<long, (MapPos First, MapPos Last, bool Upgraded)> ends = new();

    /// <summary>
    /// The crossing look the kinds follow (<see cref="SetLook"/>).
    /// </summary>
    public StreetCrossingMode Look { get; private set; }

    /// <param name="look">the crossing look to start with</param>
    public FlagNodes(StreetCrossingMode look) => Look = look;

    /// <summary>
    /// The nodes (each has at least one street).
    /// </summary>
    public int Count => nodes.Count;

    /// <summary>
    /// The cells that hold a node.
    /// </summary>
    public IEnumerable<MapPos> Cells => nodes.Keys;

    /// <summary>
    /// The node on a cell, or false.
    /// </summary>
    public bool TryGet(MapPos cell, out Node node) => nodes.TryGetValue(cell, out node!);

    /// <summary>
    /// Whether the street of an id is an upgraded one (false for one not known).
    /// </summary>
    public bool IsUpgraded(long street) => ends.TryGetValue(street, out var e) && e.Upgraded;

    /// <summary>
    /// Attaches a street to the nodes on its first and last cell, made where none is; a street known already changes nothing.
    /// <paramref name="paved"/>: the street's look takes the paved set (<see cref="StreetLook.Paved"/>, the original's
    /// upgraded street).
    /// </summary>
    public void Add(long street, MapPos first, MapPos last, bool paved)
    {
        bool upgraded = paved;
        if (!ends.TryAdd(street, (first, last, upgraded))) return;
        Attach(first, street, upgraded);
        Attach(last, street, upgraded);
    }

    void Attach(MapPos cell, long street, bool upgraded)
    {
        if (!nodes.TryGetValue(cell, out var node)) nodes[cell] = node = new Node();
        node.streets.Add(street);
        if (upgraded && Look == StreetCrossingMode.Paved) node.Kind1 = true;
    }

    /// <summary>
    /// Detaches a street from its two nodes; a node left without a street goes. False for a street not known.
    /// </summary>
    public bool Remove(long street)
    {
        if (!ends.Remove(street, out var e)) return false;
        Detach(e.First, street);
        Detach(e.Last, street);
        return true;
    }

    void Detach(MapPos cell, long street)
    {
        if (!nodes.TryGetValue(cell, out var node)) return;
        node.streets.Remove(street);
        if (node.streets.Count == 0) nodes.Remove(cell);
    }

    /// <summary>
    /// A street became an upgraded one: both its nodes are promoted to kind 1; the cells whose kind changed go to
    /// <paramref name="changed"/>. False for a street not known.
    /// </summary>
    public bool Upgrade(long street, List<MapPos>? changed)
    {
        if (!ends.TryGetValue(street, out var e)) return false;
        ends[street] = e with { Upgraded = true };
        Promote(e.First, changed);
        Promote(e.Last, changed);
        return true;
    }

    void Promote(MapPos cell, List<MapPos>? changed)
    {
        if (!nodes.TryGetValue(cell, out var node)) return;
        node.Promoted = true;
        if (node.Kind1) return;
        node.Kind1 = true;
        changed?.Add(cell);
    }

    /// <summary>
    /// Another crossing look: each node's kind again (kind 1 when promoted, or with paved crossings when one of its streets is
    /// upgraded); the cells whose kind changed go to <paramref name="changed"/>. The same look changes nothing.
    /// </summary>
    public void SetLook(StreetCrossingMode look, List<MapPos>? changed)
    {
        if (look == Look) return;
        Look = look;
        foreach (var (cell, node) in nodes)
        {
            bool kind1 = node.Promoted || look == StreetCrossingMode.Paved && HasUpgraded(node);
            if (kind1 == node.Kind1) continue;
            node.Kind1 = kind1;
            changed?.Add(cell);
        }
    }

    /// <summary>
    /// Whether an upgraded street ends at the node.
    /// </summary>
    public bool HasUpgraded(Node node)
    {
        foreach (var id in node.streets)
            if (IsUpgraded(id)) return true;
        return false;
    }

    /// <summary>
    /// Forgets every node and street (the look stays).
    /// </summary>
    public void Clear()
    {
        nodes.Clear();
        ends.Clear();
    }
}
