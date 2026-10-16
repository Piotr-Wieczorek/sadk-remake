using Core.Game.Village.Kernels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

// A construction site (NVillage::Construction, village-buildings.md §2.4, §3.4): the builder request of every tick, the calls
// the builder's movies make (NMovie::ConstructBuilding S 0077daf0, NMovie::Construct S 0077fb50 / S 0077fe70), the pause and
// the continue. The arithmetic is the kernels' (ConstructionSite, ConstructWork); this file binds them to the building, the
// orders, the requests and the events.
public sealed partial class VillageSystem
{
    /// <summary>
    /// <c>Construction::Update</c> S 0055ea90 with <c>RequestBuilder</c> S 0055e970: while work remains, no builder is bound,
    /// the site is not paused and the building has no open order for the owner tribe's constructor good
    /// (<c>tp_setConstructor</c>, <c>TribeProperty+0xc0</c>), one settler order for that good is created.
    /// </summary>
    void UpdateConstructionSite(Building b)
    {
        var site = b.Construction;
        if (!site.IsUnderConstruction || b.Builder.IsValid || site.Paused) return;
        if (OwnerTribeDef(b)?.Constructor?.Entry is not { } constructor || b.HasOrderFor(constructor)) return;
        CreateBuildingOrder(b, constructor);
    }

    /// <summary>
    /// The type the effective construction builds (<c>Construction+0x0c</c>).
    /// </summary>
    static BuildingDef SiteType(Building b) => (BuildingDef)(b.ConstructionType ?? b.Type!).Definition;

    /// <summary>
    /// The builder's decision (state 7 of <c>NMovie::ConstructBuilding</c> S 0077daf0, step 1 of §3.4): whether the builder
    /// works now (<see cref="ConstructionSite.BuilderCanWork"/> on the effective construction with the frame list of the
    /// building's <b>current</b> type); false on a paused site, which ends the builder's job.
    /// </summary>
    public bool BuilderCanWork(Building b) => b.EffectiveConstruction.BuilderCanWork(b.Definition.Construction.FrameCost);

    /// <summary>
    /// <c>Construct::Start</c> S 0077fe70 on the effective construction: a new unit of work (its <c>workPerStroke</c> fixed) and
    /// one unit taken from the site stock (<see cref="ConstructWork.Start"/>). <c>constructTime</c> is
    /// <c>cfg_setConstructTime</c> (<c>GameConfig+0x18</c>).
    /// </summary>
    public ConstructWork StartConstructWork(Building b)
    {
        var work = new ConstructWork();
        var type = SiteType(b);
        work.Start(b.EffectiveConstruction, type.Construction.FrameCost, type.Construction.Cost, GameConfig.ConstructTime);
        World.Emit(new BuildingStockChanged(b.Id));
        return work;
    }

    /// <summary>
    /// <c>Construct::Update</c> S 0077fb50 for an update in which the builder does not move (<see cref="ConstructWork.Update"/>):
    /// a stroke advances the work (<c>AdvanceWork</c> S 0055eff0) and is announced (<see cref="ConstructionChanged"/>); the
    /// "building completed" notification (<see cref="OnBuildWorkDone"/>) comes only when the main phase drops below 0; the
    /// final stroke after the fourth position completes a site with no work left (<see cref="CompleteConstruction"/>, the site
    /// stock cleared).
    /// </summary>
    public ConstructStep UpdateConstructWork(Building b, ConstructWork work, bool hammerEnded)
    {
        var site = b.EffectiveConstruction;
        bool wasUnderConstruction = site.IsUnderConstruction;
        var step = work.Update(site, hammerEnded, GameConfig.ConstructTime);
        if (step.BuildingCompleted) OnBuildWorkDone(b);
        if (step.SiteCompleted)
        {
            // Construction::Complete S 0055ef00: the requests cleared; the kernel zeroed the fractions and the site stock
            b.Requests.ClearAll();
            World.Emit(new BuildingStockChanged(b.Id));
        }
        if (step.Kind is ConstructStepKind.Stroke or ConstructStepKind.Finished && (wasUnderConstruction || step.SiteCompleted))
            World.Emit(new ConstructionChanged(b.Id, site.RemainingA, site.RemainingB, site.Paused));
        return step;
    }

    /// <summary>
    /// The end of <c>NMovie::ConstructBuilding</c> S 0077daf0 after a <c>Construct</c> action: when both phases are done the
    /// owner gets <c>!Building constructed</c> (category 7, the name of the site's type, at the anchor) and the job ends (true);
    /// otherwise the builder decides again (false).
    /// </summary>
    public bool FinishConstructAction(Building b)
    {
        if (b.EffectiveConstruction.IsUnderConstruction) return false;
        World.Emit(new MessagePosted(b.Owner, "!Building constructed", 7, b.Cell) { Args = new[] { SiteType(b).Name } });
        return true;
    }

    /// <summary>
    /// <c>Construction::OnBuildWorkDone</c> S 0055eec0: the "building completed" notification (<see cref="BuildingCompleted"/>)
    /// and, for a territory building whose territory is not active yet, the initial soldier kind
    /// (<c>Military::SelectInitialSoldierKind</c> S 0055fce0: 1 when the owner has no stocked soldier of class 0 in the player's
    /// stock, <c>Player_CountStockedSoldiersOfClass</c> S 005324d0; else 0).
    /// </summary>
    void OnBuildWorkDone(Building b)
    {
        World.Emit(new BuildingCompleted(b.Id));
        if (b.Definition.Military.TerritoryBuilding && !b.TerritoryActive) b.SoldierKind = CountStockedSoldiersOfKind(b.Owner, 0) == 0 ? 1 : 0;
    }

    /// <summary>
    /// <c>Construction::ReleaseBuilder</c>: the bound builder unlinked (its site cleared), or the open orders for the owner
    /// tribe's constructor good cancelled (<c>CancelOrdersForGood</c> S 0055bcd0).
    /// </summary>
    void ReleaseBuilder(Building b)
    {
        if (b.Builder.IsValid)
        {
            SetSite(b.Builder, EntityId.None);
            b.Builder = EntityId.None;
        }
        else if (OwnerTribeDef(b)?.Constructor?.Entry is { } constructor) CancelOrdersForGood(b, constructor);
    }

    /// <summary>
    /// The builder is gone (its destructor, or it left the site): the reference cleared, so the next tick orders another.
    /// </summary>
    public void UnlinkBuilder(Building b, EntityId builder)
    {
        if (b.Builder == builder) b.Builder = EntityId.None;
    }

    /// <summary>
    /// Command 0x20029 (<c>HandleAbortConstruction</c> S 00782fc0 → <c>Construction::AbortAndReturnGoods</c> S 0055ed30): only
    /// while the effective construction has work left and is not paused: the ware requests cleared, the builder released, the
    /// site stock put on the entrance flag in ascending good order until the flag is full for a good
    /// (<see cref="ConstructionSite.Pause"/>; <c>CreatePackageAt</c> S 0064cd90), the site paused. Progress is kept.
    /// </summary>
    public bool PauseConstruction(Building b)
    {
        var site = b.EffectiveConstruction;
        if (!site.IsUnderConstruction || site.Paused) return false;
        b.Requests.ClearAll();
        ReleaseBuilder(b);
        var flag = EntranceFlagOf(b);
        site.Pause(g => flag is null || TransportSys is null || flag.Stacks.IsFullForGood(g), g => TransportSys!.PutPackageOnFlag(flag!, g));
        World.Emit(new ConstructionChanged(b.Id, site.RemainingA, site.RemainingB, site.Paused));
        World.Emit(new BuildingStockChanged(b.Id));
        return true;
    }

    /// <summary>
    /// Command 0x2002a (<c>HandleCommand_2002A</c> S 00782840 → S 0055eeb0): only on a paused effective construction: every unit
    /// not yet built in and not in the site stock requested again (<c>RequestMaterials</c>, the float32 skip count of
    /// <see cref="ConstructionSite.SkipCount"/>), the pause lifted; the next tick's builder request brings a builder.
    /// </summary>
    public bool ContinueConstruction(Building b)
    {
        var site = b.EffectiveConstruction;
        if (!site.Paused) return false;
        var type = SiteType(b);
        site.Continue(type.Construction.FrameCost, type.Construction.Cost, b.Requests.AddRequest);
        World.Emit(new ConstructionChanged(b.Id, site.RemainingA, site.RemainingB, site.Paused));
        return true;
    }

    /// <summary>
    /// <c>Depot::CollectGoods</c> S 0055aca0 (§3.19), called by the transport when a package is delivered into the building:
    /// during an upgrade with work left one unit goes to the upgrade's site stock and execution goes on (upgrades are not built);
    /// then, while the building's own construction has work, one unit to its site stock, else one to the output stock of a
    /// <c>depot</c> type or the input stock of any other; then one open request for the good is cancelled
    /// (<c>NeedGoods::CancelRequest</c> S 0064e3a0).
    /// </summary>
    public void CollectGoods(Building b, RegistryEntry good)
    {
        if (b.Construction.IsUnderConstruction) b.Construction.Stock.AddOne(good);
        else if (b.Definition.Depot) b.OutputStock.AddOne(good);
        else b.InputStock.AddOne(good);
        b.Requests.CancelRequest(good);
        World.Emit(new BuildingStockChanged(b.Id));
    }
}
