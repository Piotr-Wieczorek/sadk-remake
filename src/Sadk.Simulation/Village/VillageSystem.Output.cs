using Core.Game.Military;
using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// What the presentation draws of the buildings besides their events (docs/remake/sim-boundary.md §4.4): each building's render
/// inputs (<see cref="BuildingRenderInputsChanged"/>) and a site's stock (<see cref="SiteStockChanged"/>), announced where they
/// changed. A building is marked where a source of them is written (<see cref="MarkRenderInputs"/>): its own fields (the
/// entrance flag, the territory updater, the soldier kind, the flag's count, the workers, the enemy distance, the catapult's
/// shot, the upgrade), its added event, a change of one of its workers or soldiers (their arrival and presence), and every
/// building when a sacrifice table changes (the buffs). A site under construction and a headquarters are compared after every
/// tick: their stocks (the pile, the stored soldiers the flag counts) change with every delivery.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IRenderInputSource
{
    // the buildings marked since the last announcement, in the order they were marked, and those compared after every tick; the
    // sacrifice tables' version at the last announcement: the presentation's bookkeeping, neither saved nor hashed
    readonly List<Building> marked = new();
    readonly List<Building> watched = new();
    int sacrificeVersion;
    SacrificeSystem? sacrificeTables;
    bool sacrificeTablesFound;

    /// <summary>
    /// Marks a building for the next announcement: a source of its render inputs or its site stock was written. Only
    /// bookkeeping: the building is compared with what it announced last when the announcement runs.
    /// </summary>
    internal void MarkRenderInputs(Building b)
    {
        if (b.RenderMarked) return;
        b.RenderMarked = true;
        marked.Add(b);
    }

    /// <summary>
    /// Marks the workers of a building for the settlers' collection (<see cref="Settlers.SettlerSystem.MarkRenderInputs"/>): a link their
    /// inputs read changed (the deposit, the field, the animal, the type).
    /// </summary>
    internal void MarkWorkersRenderInputs(Building b)
    {
        if (SettlerSys is not { } settlers) return;
        var slots = b.WorkerSlots;
        for (int i = 0; i < slots.Count; i++)
            if (slots[i].IsValid && settlers.ById(slots[i]) is { } w) settlers.MarkRenderInputs(w);
    }

    /// <summary>
    /// A building's render inputs now, each as the view named in <see cref="BuildingRenderInputs"/> answers it. Only reads.
    /// </summary>
    [ModApi(Since = "0.3")]
    public BuildingRenderInputs RenderInputsOf(Building b) => RenderInputsOf(b, BuffsOf(b));

    BuildingRenderInputs RenderInputsOf(Building b, BuildingBuffState buffs)
    {
        IMilitaryBuildingView military = b;
        return new BuildingRenderInputs(EntranceFlagCell(b), IsOccupied(b), b.TerritoryActive, military.FlagSoldierCount, b.SoldierKind,
            military.Zone, military.CatapultFireStamp > 0f, b.UnderConstruction, buffs);
    }

    /// <summary>
    /// <see cref="BuildingRenderInputsChanged"/> and <see cref="SiteStockChanged"/> for every building, in the buildings' order,
    /// whose inputs or site stock differ from those it announced last (<see cref="Building.AnnouncedInputs"/>,
    /// <see cref="Building.AnnouncedSiteStock"/>, the presentation's bookkeeping: neither saved nor hashed). Only reads the
    /// world.
    /// </summary>
    public void AnnounceRenderInputs()
    {
        for (int i = 0; i < marked.Count; i++) marked[i].RenderMarked = false;
        marked.Clear();
        sacrificeVersion = SacrificeTables()?.ModifiersVersion ?? 0;
        // the two lookups the buffs need, once for the whole row
        var sacrifices = World.View<ISacrificesView>();
        var productAmount = World.Rules.TryGet<IProductAmountRule>(out var rule) ? rule : null;
        for (int i = 0; i < buildings.Count; i++) Announce(buildings[i], sacrifices, productAmount);
    }

    /// <summary>
    /// <see cref="AnnounceRenderInputs"/> for the buildings marked since the last announcement, in the order they were marked,
    /// those still standing, then for the sites under construction and the headquarters; every building when a sacrifice table
    /// changed, and after every tick while the buffs read a sacrifices view other than core.game's tables (a mod's system offers
    /// <see cref="ISacrificesView"/> first: no write of its values is seen). The rule <c>production.productAmount</c> the buffs
    /// ask is a function of its query alone, whose inputs are marked. With <see cref="World.CheckRenderInputMarks"/> the others
    /// are compared as well.
    /// </summary>
    public void AnnounceMarkedRenderInputs()
    {
        var tables = SacrificeTables();
        var sacrifices = World.View<ISacrificesView>();
        // a sacrifice table changed, or the buffs come from elsewhere: every building's buffs
        if (tables?.ModifiersVersion is { } version && version != sacrificeVersion || sacrifices is not null && !ReferenceEquals(sacrifices, tables))
        {
            sacrificeVersion = tables?.ModifiersVersion ?? 0;
            for (int i = 0; i < buildings.Count; i++) MarkRenderInputs(buildings[i]);
        }
        var productAmount = World.Rules.TryGet<IProductAmountRule>(out var rule) ? rule : null;
        for (int i = 0; i < marked.Count; i++)
        {
            var b = marked[i];
            b.RenderMarked = false;
            if (ReferenceEquals(ById(b.Id), b)) Announce(b, sacrifices, productAmount);
        }
        marked.Clear();
        int kept = 0;
        for (int i = 0; i < watched.Count; i++)
        {
            var b = watched[i];
            if (!ReferenceEquals(ById(b.Id), b)) b.RenderWatched = false;
            else Announce(b, sacrifices, productAmount);
            if (b.RenderWatched) watched[kept++] = b;
        }
        watched.RemoveRange(kept, watched.Count - kept);
        if (!World.CheckRenderInputMarks) return;
        for (int i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            var inputs = RenderInputsOf(b, sacrifices is null ? default : BuffsOf(b, sacrifices, productAmount));
            if (inputs != b.AnnouncedInputs)
                throw new InvalidOperationException($"after tick {World.Tick}: building {b.Id} ({b.Type?.Key}) has the render inputs {inputs}, announced {b.AnnouncedInputs}, unmarked");
            if (SiteStockDiffers(b))
                throw new InvalidOperationException($"after tick {World.Tick}: building {b.Id} ({b.Type?.Key}) changed its site stock, unmarked");
        }
    }

    // the sacrifices' tables, looked up once: their version tells when the buffs may have changed
    SacrificeSystem? SacrificeTables()
    {
        if (sacrificeTablesFound) return sacrificeTables;
        sacrificeTablesFound = true;
        return sacrificeTables = World.TryGetSystem<SacrificeSystem>(out var s) ? s : null;
    }

    // one building of an announcement: its inputs and site stock when they changed, and whether it is compared after every
    // tick (its stocks change with every delivery)
    void Announce(Building b, ISacrificesView? sacrifices, IProductAmountRule? productAmount)
    {
        var inputs = RenderInputsOf(b, sacrifices is null ? default : BuffsOf(b, sacrifices, productAmount));
        if (inputs != b.AnnouncedInputs)
        {
            b.AnnouncedInputs = inputs;
            World.Emit(new BuildingRenderInputsChanged(b.Id, inputs));
        }
        AnnounceSiteStock(b);
        bool watch = b.UnderConstruction || IsHeadquartersType(b.Definition);
        if (watch && !b.RenderWatched) watched.Add(b);
        b.RenderWatched = watch;
    }

    /// <summary>
    /// <see cref="SiteStockChanged"/> when the site stock the material pile shows differs from the one the building announced
    /// last: the building's own construction's stock while it is under construction and no upgrade runs (the scaffold reads the
    /// logic building's own construction, <c>BuildStacks</c> S 006d8240; an upgrade makes none), the goods with a count above 0
    /// in the stock map's order. Compared in place, a new list only when it changed.
    /// </summary>
    public void AnnounceSiteStock(Building b)
    {
        if (!SiteStockDiffers(b)) return;
        var stock = SiteStockOf(b);
        int count = 0;
        if (stock is not null)
            for (int i = 0; i < stock.EntryCount; i++)
                if (stock.EntryAt(i).Value > 0) count++;
        var now = count == 0 ? [] : new (RegistryEntry Good, int Count)[count];
        for (int i = 0, at = 0; at < count; i++)
        {
            var entry = stock!.EntryAt(i);
            if (entry.Value > 0) now[at++] = (entry.Key, entry.Value);
        }
        b.AnnouncedSiteStock = now;
        World.Emit(new SiteStockChanged(b.Id, now));
    }

    static Logic.Stock? SiteStockOf(Building b) => b.UnderConstruction && !b.Upgrade.Active ? b.Construction.Stock : null;

    // the site stock differs from the one announced last, compared in place
    static bool SiteStockDiffers(Building b)
    {
        var stock = SiteStockOf(b);
        var announced = b.AnnouncedSiteStock;
        int count = 0;
        if (stock is not null)
            for (int i = 0; i < stock.EntryCount; i++)
            {
                var entry = stock.EntryAt(i);
                if (entry.Value <= 0) continue;
                if (count >= announced.Length || !ReferenceEquals(announced[count].Good, entry.Key) || announced[count].Count != entry.Value) return true;
                count++;
            }
        return count != announced.Length;
    }
}
