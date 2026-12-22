using Core.Game.Map;
using Core.Game.Map.Kernels;
using Core.Game.Net;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Streets;

/// <summary>
/// <c>ai::ai::AiFlagSearchQuery</c> (<c>Init</c> S 005a94a0; ai-player.md §3.7): the predicate of the AI's flag flood fill.
/// <list type="bullet">
/// <item><c>CanExpandCell</c> S 005a94e0: the start cell always; another cell must not have the deposit bit 0x80, must be
/// walkable (<c>Map_IsCellWalkable</c>) or, with <see cref="AllowShallowWater"/>, shallow water, and lie within hex distance
/// 10 of the origin.</item>
/// <item><c>IsTargetFlag</c> S 005a9580: a flag of the player on the cell (<c>GetFlagAtPos</c>, any owner, then the owner
/// test) whose walking net continent (kind 1, flag +0x50) differs from <see cref="SourceContinent"/> (the test is skipped
/// when that id is not valid) and whose cell is not in <see cref="Tried"/>.</item>
/// </list>
/// </summary>
public sealed class AiFlagSearch : IFloodFillPredicate
{
    readonly MapSystem map;
    readonly StreetNetSystem net;

    public AiFlagSearch(MapSystem map, StreetNetSystem net, MapPos origin, int player, IReadOnlyList<MapPos> tried, EntityId sourceContinent,
        bool allowShallowWater, int radius = 10)
    {
        this.map = map;
        this.net = net;
        Reset(origin, player, tried, sourceContinent, allowShallowWater, radius);
    }

    /// <summary>
    /// The search set up again for another question (<c>Init</c> S 005a94a0), its result cleared: the computer players keep
    /// one per system (<see cref="ComputerPlayerSystem.FlagSearch"/>), so a search allocates nothing.
    /// </summary>
    public AiFlagSearch Reset(MapPos origin, int player, IReadOnlyList<MapPos> tried, EntityId sourceContinent, bool allowShallowWater, int radius)
    {
        Radius = radius;
        Origin = origin;
        Player = player;
        Tried = tried;
        SourceContinent = sourceContinent;
        AllowShallowWater = allowShallowWater;
        Found = null;
        return this;
    }

    public MapPos Origin { get; private set; }

    /// <summary>
    /// How far from <see cref="Origin"/> the search walks (10 in the original, <c>CanExpandCell</c> S 005a94e0; the profile's
    /// <see cref="Sadk.Engine.Content.AiLimitsSection.FlagSearchRadius"/>).
    /// </summary>
    public int Radius { get; private set; }
    public int Player { get; private set; }
    public IReadOnlyList<MapPos> Tried { get; private set; } = Array.Empty<MapPos>();
    public EntityId SourceContinent { get; private set; }
    public bool AllowShallowWater { get; private set; }

    /// <summary>
    /// +0x10: the flag the search stopped at.
    /// </summary>
    public Flag? Found { get; private set; }

    public bool CanExpand(GridCell from, GridCell to)
    {
        if (from == to) return true;
        var c = MapGrid.Of(to);
        // the distance first: every test is a pure read, so the cheapest decides first
        if (HexGrid.Distance(c, Origin) > Radius) return false;
        if (map.HasBits(c, GridBits.Deposit)) return false;
        return map.Grid.IsWalkable(to) || (AllowShallowWater && StreetRules.IsShallowWaterCell(map, c, net.MaxWaterStreetDepth));
    }

    public bool Visit(GridCell cell)
    {
        var c = MapGrid.Of(cell);
        if (net.FlagAt(c) is not { } f || f.Owner != Player) return false;
        if (SourceContinent.IsValid && f.NetContinent(1) == SourceContinent) return false;
        if (Tried.Contains(c)) return false;
        Found = f;
        return true;
    }

    /// <summary>
    /// The search as a value-type predicate (<see cref="FloodFill.Run{TPredicate}"/>): its two tests called directly, not through
    /// the interface, in the computer players' street search (<see cref="ComputerPlayerSystem.FindStreetFlag"/>), which runs a
    /// flood fill for one of every player's flags each street tick.
    /// </summary>
    public readonly struct Direct(AiFlagSearch search) : IFloodFillPredicate
    {
        /// <inheritdoc/>
        public bool CanExpand(GridCell from, GridCell to) => search.CanExpand(from, to);

        /// <inheritdoc/>
        public bool Visit(GridCell cell) => search.Visit(cell);
    }
}
