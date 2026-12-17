using Core.Game.Military;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// What the presentation draws of the buildings besides their events (docs/remake/sim-boundary.md §4.4): each building's render
/// inputs (<see cref="BuildingRenderInputsChanged"/>) and a site's stock (<see cref="SiteStockChanged"/>), announced where they
/// changed.
/// </para>
/// </remarks>
public sealed partial class VillageSystem : IRenderInputSource
{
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
        // the two lookups the buffs need, once for the whole row
        var sacrifices = World.View<ISacrificesView>();
        var productAmount = World.Rules.TryGet<IProductAmountRule>(out var rule) ? rule : null;
        for (int i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            var inputs = RenderInputsOf(b, sacrifices is null ? default : BuffsOf(b, sacrifices, productAmount));
            if (inputs != b.AnnouncedInputs)
            {
                b.AnnouncedInputs = inputs;
                World.Emit(new BuildingRenderInputsChanged(b.Id, inputs));
            }
            AnnounceSiteStock(b);
        }
    }

    /// <summary>
    /// <see cref="SiteStockChanged"/> when the site stock the material pile shows differs from the one the building announced
    /// last: the building's own construction's stock while it is under construction and no upgrade runs (the scaffold reads the
    /// logic building's own construction, <c>BuildStacks</c> S 006d8240; an upgrade makes none), the goods with a count above 0
    /// in the stock map's order. Compared in place, a new list only when it changed.
    /// </summary>
    public void AnnounceSiteStock(Building b)
    {
        var stock = b.UnderConstruction && !b.Upgrade.Active ? b.Construction.Stock : null;
        var announced = b.AnnouncedSiteStock;
        int count = 0;
        bool same = true;
        if (stock is not null)
            for (int i = 0; i < stock.EntryCount; i++)
            {
                var entry = stock.EntryAt(i);
                if (entry.Value <= 0) continue;
                same = same && count < announced.Length && ReferenceEquals(announced[count].Good, entry.Key) && announced[count].Count == entry.Value;
                count++;
            }
        if (same && count == announced.Length) return;
        var now = count == 0 ? [] : new (RegistryEntry Good, int Count)[count];
        for (int i = 0, at = 0; at < count; i++)
        {
            var entry = stock!.EntryAt(i);
            if (entry.Value > 0) now[at++] = (entry.Key, entry.Value);
        }
        b.AnnouncedSiteStock = now;
        World.Emit(new SiteStockChanged(b.Id, now));
    }
}
