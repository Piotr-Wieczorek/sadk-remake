using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Presentation.Simulation;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// The presentation adapter from the simulation's packages, flags and construction sites to the goods layer
/// (docs/remake/sim-boundary.md §5, §6.2; renderer.md §14), in the original's callback order:
/// <list type="bullet">
/// <item><description><c>EntityAdded</c> / <c>EntityRemoved</c> of a flag → its pile (<c>Scene::OnFlagCreated</c> S 00682ca0,
/// <c>OnFlagRemoved</c> S 00682de0);</description></item>
/// <item><description><c>EntityAdded</c> / <c>EntityRemoved</c> of a package → its item (the scene's slots +0x60 and +0x64,
/// <c>CreateItemForLogicItem</c> S 0069def0, <c>OnLogicItemDestroyed</c> S 0067f1e0), named by the good's <c>gp_setName</c>;</description></item>
/// <item><description><see cref="PackagePile"/> → the item onto or off its flag's pile (slots +0x68 and +0x6c, S 0069c920,
/// S 0069c960), in event order, so the slots follow the callbacks' order;</description></item>
/// <item><description>after the frame's ticks (<see cref="Sample"/>): the holder of every package's item from the package's view
/// (<c>UpdateAllCarrierAttachments</c> S 0069c4e0, run by <c>Scene::SyncLogicTick</c> once per tick; here once per frame,
/// from the state after its last tick), and the material piles of the construction sites.</description></item>
/// </list>
/// </summary>
public sealed class GoodsFeed(ItemLayer layer, MapGeometry geometry)
{
    readonly Dictionary<long, MapPos> flags = new();
    readonly HashSet<long> packages = new();
    // the construction sites and the stock their material pile shows (the original's cached revision, +0x44)
    readonly Dictionary<long, (MapPos Cell, List<(string Good, int Count)>? Shown)> sites = new();
    readonly List<long> scratch = new();
    // a site's stock as the frame read it, before it is compared with the shown one
    readonly List<(RegistryEntry Good, int Count)> stockScratch = new();

    /// <summary>
    /// The tick of the last record applied.
    /// </summary>
    public int Tick { get; private set; }

    /// <summary>
    /// The packages whose items the feed made.
    /// </summary>
    public int Count => packages.Count;

    /// <summary>
    /// One published record's events, in order.
    /// </summary>
    public void Apply(TickRecord record)
    {
        Tick = record.Tick;
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case EntityAdded a when a.Kind == EntityKind.Flag:
                    flags[a.Id.Value] = a.Cell;
                    layer.AddPile(a.Id.Value, geometry.CellCenter(a.Cell));
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Flag:
                    flags.Remove(r.Id.Value);
                    layer.RemovePile(r.Id.Value);
                    break;
                case EntityAdded a when a.Kind == EntityKind.Package:
                    if (layer.Create(a.Id.Value, (a.Type?.Definition as GoodDef)?.Name ?? a.Type?.Key ?? "")) packages.Add(a.Id.Value);
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Package:
                    packages.Remove(r.Id.Value);
                    layer.Destroy(r.Id.Value);
                    break;
                case PackagePile p:
                    if (p.Attached) layer.AddToPile(p.Package.Value, p.Flag.Value);
                    else layer.RemoveFromPile(p.Package.Value);
                    break;
                case BuildingAdded b when b.RemainingA > 0 || b.RemainingB > 0:
                    sites[b.Id.Value] = (b.Cell, null);
                    break;
                case BuildingCompleted c:
                    if (sites.Remove(c.Id.Value)) layer.RemoveScaffold(c.Id.Value);
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Building:
                    if (sites.Remove(r.Id.Value)) layer.RemoveScaffold(r.Id.Value);
                    break;
            }
    }

    /// <summary>
    /// After the frame's ticks: every package item's holder from its view (lying on a flag, its carrier, its ship), then the
    /// material pile of every site whose stock changed (<c>RebuildIfSourceChanged</c> S 006d82f0 compares the stock's revision
    /// every frame; here the stock itself, once per frame with ticks).
    /// </summary>
    public void Sample(IWorldView world)
    {
        using (FrameProfile.Time("goods.holders"))
            foreach (long id in packages)
            {
                if (!world.TryGet<IPackageView>(new EntityId(id), out var p)) continue;
                long ship = world.TryGet<IPackageCargoView>(new EntityId(id), out var cargo) && cargo.CargoShip.IsValid ? cargo.CargoShip.Value : 0;
                layer.UpdateHolder(id, p.PlacedOnFlag, p.Carrier.IsValid ? p.Carrier.Value : 0, ship);
            }
        scratch.Clear();
        scratch.AddRange(sites.Keys);
        using (FrameProfile.Time("goods.sites"))
            foreach (long id in scratch) Rebuild(world, id);
    }

    // the site's stock as the original's scaffold reads it (the effective construction's stock map, BuildStacks S 006d8240);
    // the pile stands between the anchor and the entrance flag (ScaffoldLayout.Origin)
    void Rebuild(IWorldView world, long id)
    {
        if (!sites.TryGetValue(id, out var site) || !world.TryGet<IBuildingView>(new EntityId(id), out var b)) return;
        if (!b.UnderConstruction)
        {
            sites.Remove(id);
            layer.RemoveScaffold(id);
            return;
        }
        if (!world.TryGet<IEntityView>(b.EntranceFlag, out var flag)) return;
        if (!ReadSiteStock(b, stockScratch) || site.Shown is { } shown && SameStock(shown, stockScratch)) return;
        var stock = new List<(string Good, int Count)>(stockScratch.Count);
        foreach (var (good, count) in stockScratch) stock.Add((NameOf(good), count));
        sites[id] = (site.Cell, stock);
        layer.SetScaffold(id, ScaffoldLayout.Origin(geometry.CellCenter(site.Cell), geometry.CellCenter(flag.Cell)), stock);
    }

    // the site stock in the stock map's order (std::map keyed by the good id, compared as a signed int; BuildStacks
    // S 006d8240 takes the goods with a count above 0); the scaffold reads the building's own construction (logic building
    // +0x44, +0x10), and an upgrade makes none (Building::Update S 006abcf0 creates it only while under construction). Read
    // into a list kept for it, so a site whose stock stands still costs no garbage
    static bool ReadSiteStock(IBuildingView b, List<(RegistryEntry Good, int Count)> into)
    {
        into.Clear();
        if (b.Upgrading) return false;
        foreach (var kv in b.SiteStock)
            if (kv.Value > 0) into.Add((kv.Key, kv.Value));
        into.Sort(ById.Instance);
        return true;
    }

    static bool SameStock(List<(string Good, int Count)> shown, List<(RegistryEntry Good, int Count)> stock)
    {
        if (shown.Count != stock.Count) return false;
        for (int i = 0; i < shown.Count; i++)
            if (shown[i].Count != stock[i].Count || shown[i].Good != NameOf(stock[i].Good)) return false;
        return true;
    }

    static string NameOf(RegistryEntry good) => (good.Definition as GoodDef)?.Name ?? good.Key;

    sealed class ById : IComparer<(RegistryEntry Good, int Count)>
    {
        public static readonly ById Instance = new();
        public int Compare((RegistryEntry Good, int Count) a, (RegistryEntry Good, int Count) b) => a.Good.Id.CompareTo(b.Good.Id);
    }
}
