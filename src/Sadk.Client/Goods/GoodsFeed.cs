using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Presentation.Simulation;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// The presentation adapter from the simulation's packages, flags and construction sites to the goods layer
/// (docs/remake/sim-boundary.md §4.4, §5; renderer.md §14), fed by the tick records alone, in the original's callback order:
/// <list type="bullet">
/// <item><description><c>EntityAdded</c> / <c>EntityRemoved</c> of a flag → its pile (<c>Scene::OnFlagCreated</c> S 00682ca0,
/// <c>OnFlagRemoved</c> S 00682de0);</description></item>
/// <item><description><c>EntityAdded</c> / <c>EntityRemoved</c> of a package → its item (the scene's slots +0x60 and +0x64,
/// <c>CreateItemForLogicItem</c> S 0069def0, <c>OnLogicItemDestroyed</c> S 0067f1e0), named by the good's <c>gp_setName</c>;</description></item>
/// <item><description><see cref="PackagePile"/> → the item onto or off its flag's pile (slots +0x68 and +0x6c, S 0069c920,
/// S 0069c960), in event order, so the slots follow the callbacks' order;</description></item>
/// <item><description><see cref="PackageHolderChanged"/> → where the package is held (lying on a flag, its carrier, its ship),
/// kept per package; after a tick's events the holder rule runs for the items it can still change
/// (<c>UpdateAllCarrierAttachments</c> S 0069c4e0, run by <c>Scene::SyncLogicTick</c> once per tick for every item: an item
/// whose update changed nothing stays as it is until its holder or its pile changes, so only those are updated again);</description></item>
/// <item><description><see cref="SiteStockChanged"/> and the entrance flag's cell of <see cref="BuildingRenderInputsChanged"/> →
/// the material pile of a construction site (<c>RebuildIfSourceChanged</c> S 006d82f0 compares the stock's revision every
/// frame; here the simulation announces the stock when it changed).</description></item>
/// </list>
/// </summary>
public sealed class GoodsFeed(ItemLayer layer, MapGeometry geometry)
{
    // where a package is held, as the records last said (PackageHolderChanged)
    readonly record struct Holder(bool Lying, long Carrier, long Ship);

    // a construction site: its anchor, its entrance flag's cell (none until the records give it), the stock announced last and
    // whether its material pile was laid from them
    sealed class Site(MapPos cell)
    {
        public readonly MapPos Cell = cell;
        public MapPos Flag = MapPos.None;
        public IReadOnlyList<(RegistryEntry Good, int Count)> Stock = [];
        public bool Shown;
    }

    readonly Dictionary<long, MapPos> flags = new();
    readonly Dictionary<long, Holder> packages = new();
    // the packages whose item the next holder update may still change: their holder or pile changed, or the last update
    // changed the item's binding (a change of binding takes effect with the next tick's update, as in the original)
    readonly HashSet<long> unsettled = new();
    readonly List<long> scratch = new();
    readonly Dictionary<long, Site> sites = new();

    /// <summary>
    /// The tick of the last record applied.
    /// </summary>
    public int Tick { get; private set; }

    /// <summary>
    /// The packages whose items the feed made.
    /// </summary>
    public int Count => packages.Count;

    /// <summary>
    /// The world stands still (<see cref="FeedTarget.Standing"/>): the items' holders and the sites' piles are not followed.
    /// </summary>
    public bool Standing { get; init; }

    /// <summary>
    /// One published record's events, in order; then, for a tick's record and the build's, the holder rule
    /// (<see cref="UpdateHolders"/>).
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
                    if (layer.Create(a.Id.Value, (a.Type?.Definition as GoodDef)?.Name ?? a.Type?.Key ?? ""))
                    {
                        packages[a.Id.Value] = default;
                        unsettled.Add(a.Id.Value);
                    }
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Package:
                    packages.Remove(r.Id.Value);
                    unsettled.Remove(r.Id.Value);
                    layer.Destroy(r.Id.Value);
                    break;
                case PackagePile p:
                    if (p.Attached) layer.AddToPile(p.Package.Value, p.Flag.Value);
                    else layer.RemoveFromPile(p.Package.Value);
                    if (packages.ContainsKey(p.Package.Value)) unsettled.Add(p.Package.Value);
                    break;
                case PackageHolderChanged or BuildingRenderInputsChanged or SiteStockChanged when Standing:
                    break;
                case PackageHolderChanged h when packages.ContainsKey(h.Package.Value):
                    packages[h.Package.Value] = new Holder(h.PlacedOnFlag, h.Carrier.IsValid ? h.Carrier.Value : 0,
                        h.CargoShip.IsValid ? h.CargoShip.Value : 0);
                    unsettled.Add(h.Package.Value);
                    break;
                case BuildingAdded b when b.RemainingA > 0 || b.RemainingB > 0:
                    sites[b.Id.Value] = new Site(b.Cell);
                    break;
                case BuildingCompleted c:
                    if (sites.Remove(c.Id.Value)) layer.RemoveScaffold(c.Id.Value);
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Building:
                    if (sites.Remove(r.Id.Value)) layer.RemoveScaffold(r.Id.Value);
                    break;
                case BuildingRenderInputsChanged i when sites.TryGetValue(i.Building.Value, out var site):
                    if (!i.Inputs.UnderConstruction)
                    {
                        sites.Remove(i.Building.Value);
                        layer.RemoveScaffold(i.Building.Value);
                        break;
                    }
                    site.Flag = i.Inputs.EntranceFlag;
                    // the pile is laid once the entrance flag is there, from the stock known then
                    if (!site.Shown) Lay(i.Building.Value, site);
                    break;
                case SiteStockChanged s when sites.TryGetValue(s.Building.Value, out var site):
                    site.Stock = s.Stock;
                    Lay(s.Building.Value, site);
                    break;
            }
        // UpdateAllCarrierAttachments S 0069c4e0 runs once per logic tick; the build's record shows the world as built. The
        // record of a gap's commands waits for the next tick
        if ((!record.BetweenTicks || record.Tick < 0) && !Standing)
            using (FrameProfile.Time("goods.holders")) UpdateHolders();
    }

    /// <summary>
    /// The holder rule (<see cref="ItemLayer.UpdateHolder"/>, <c>Item::UpdateCarrierAttachment</c> S 006d09b0) for every package
    /// whose item it can still change, with the holder the records last gave; an item the update left as it was is settled
    /// until its holder or its pile changes.
    /// </summary>
    void UpdateHolders()
    {
        if (unsettled.Count == 0) return;
        scratch.Clear();
        scratch.AddRange(unsettled);
        // in id order, the order the packages were made in: the callbacks the update raises (a stack's direction handed to a
        // carrier, a hold) follow one order on every run
        scratch.Sort();
        foreach (long id in scratch)
            if (!packages.TryGetValue(id, out var h) || !layer.UpdateHolder(id, h.Lying, h.Carrier, h.Ship)) unsettled.Remove(id);
    }

    // the site's material pile from the stock the records gave (the original's scaffold reads the effective construction's
    // stock map, BuildStacks S 006d8240); it stands between the anchor and the entrance flag (ScaffoldLayout.Origin), so there
    // is none before the flag
    void Lay(long id, Site site)
    {
        if (site.Flag.IsNone) return;
        var stock = new List<(string Good, int Count)>(site.Stock.Count);
        foreach (var (good, count) in site.Stock) stock.Add((NameOf(good), count));
        site.Shown = true;
        layer.SetScaffold(id, ScaffoldLayout.Origin(geometry.CellCenter(site.Cell), geometry.CellCenter(site.Flag)), stock);
    }

    static string NameOf(RegistryEntry good) => (good.Definition as GoodDef)?.Name ?? good.Key;
}
