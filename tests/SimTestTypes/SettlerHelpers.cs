using Core.Game.Settlers;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

/// <summary>
/// Runs an action in the tick step before the settlers, where the village's order system creates settlers.
/// </summary>
[SimSystem("settlertest.before", After = "core.game.mapbatch.end", Before = "core.game.settlers")]
public sealed class SpawnBeforeSettlers : SimSystem
{
    public Action<World>? OnUpdate { get; set; }

    public override void Update() => OnUpdate?.Invoke(World);
}

/// <summary>
/// Runs an action in the tick step after the settlers, where the transport creates a carrier with a package.
/// </summary>
[SimSystem("settlertest.after", After = "core.game.settlers", Before = "core.game.transport")]
public sealed class SpawnAfterSettlers : SimSystem
{
    public Action<World>? OnUpdate { get; set; }

    public override void Update() => OnUpdate?.Invoke(World);
}

/// <summary>
/// One home building for every search: its anchor, accepting settlers on its anchor, recording what entered. It runs before
/// the village, so the settlers ask it first.
/// </summary>
[SimSystem("settlertest.homes", After = "core.game.mapbatch.begin", Before = "core.game.village")]
public sealed class OneHome : SimSystem, ISettlerHomes
{
    public HomeBuilding Home { get; set; } = HomeBuilding.None;
    public List<(EntityId Building, EntityId Settler)> Entered { get; } = new();

    public HomeBuilding FindNearest(int player, MapPos pos, HomeList list, int maxDistance, HomeSearch mode) => Home;

    public HomeBuilding Resolve(EntityId building) => building == Home.Id ? Home : HomeBuilding.None;

    public bool CanAcceptSettler(MapPos cell, Settler settler) => Home.Found && cell == Home.Anchor;

    public void OnSettlerEntered(EntityId building, Settler settler) => Entered.Add((building, settler.Id));

    public void UnlinkHome(Settler settler) => settler.Home = EntityId.None;
}

/// <summary>
/// <c>settlers.home</c>: the original's answer, each search's place logged (a test's view, not a rule's state).
/// </summary>
[SlotImplementation]
public sealed class HomeSearchLog(ISettlerHomeRule below) : SettlerHomeLayer(below)
{
    public List<HomeSearchSite> Sites { get; } = new();

    public override HomeBuilding Find(in SettlerHomeQuery q)
    {
        Sites.Add(q.Site);
        return base.Find(q);
    }
}

/// <summary>
/// <c>settlers.home</c>: an entered settler gives its value to no home.
/// </summary>
[SlotImplementation]
public sealed class NoHomeTakesTheEntered(ISettlerHomeRule below) : SettlerHomeLayer(below)
{
    public override HomeBuilding Find(in SettlerHomeQuery q) => q.Site == HomeSearchSite.Entered ? HomeBuilding.None : base.Find(q);
}

/// <summary>
/// <c>settlers.home</c>: a building the homes do not know, refused.
/// </summary>
[SlotImplementation]
public sealed class UnknownHome(ISettlerHomeRule below) : SettlerHomeLayer(below)
{
    public override HomeBuilding Find(in SettlerHomeQuery q) => new(new EntityId(12345), q.From, EntityId.None);
}
