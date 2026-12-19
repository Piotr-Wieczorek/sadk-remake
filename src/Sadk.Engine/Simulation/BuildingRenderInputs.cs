using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the drawing reads of a logic building besides its construction, upgrade and hit points, which have events of their own
/// (docs/remake/sim-boundary.md §4.4, §6.2): the original's renderer reads these of the logic every frame or tick
/// (<c>Building::CreateEntranceStreet</c> S 006aa7b0, <c>CMilitaryFlagRenderer::DrawFlags</c> S 006d2820,
/// <c>CatapultBuilding::Update</c> S 006d6000, the buff tests of <c>Building::Update</c> S 006abcf0); the simulation hands them over as a value that changes rarely
/// (<see cref="BuildingRenderInputsChanged"/>), so the presentation keeps them with its building and reads nothing of the world.
/// Each field is what the view named in it answers at the end of the tick.
/// </summary>
/// <param name="EntranceFlag">the cell of the flag in front of the door (<see cref="IBuildingView.EntranceFlag"/>, the flag's
/// <see cref="IEntityView.Cell"/>), <see cref="MapPos.None"/> while the building has none: the door path runs from it to the
/// anchor, and a site's material pile stands between the two</param>
/// <param name="Occupied">the building is occupied (<see cref="IMilitaryQueries.IsOccupied"/>, <c>Building::IsOccupied</c>
/// S 0055c400)</param>
/// <param name="TerritoryActive">its territory component is active (<see cref="IMilitaryBuildingView.TerritoryActive"/>)</param>
/// <param name="FlagSoldiers">the soldiers its military flag counts (<see cref="IMilitaryBuildingView.FlagSoldierCount"/>,
/// S 0055fd40)</param>
/// <param name="SoldierKind">the soldier kind it wants (<see cref="IMilitaryBuildingView.SoldierKind"/>, <c>Military +0x68</c>:
/// 0 sword, 1 bow)</param>
/// <param name="Zone">its proximity zone (<see cref="IMilitaryBuildingView.Zone"/>, S 0055fbb0): 0, 1 or 2, −1 while the
/// territory component is inactive</param>
/// <param name="CatapultFiring">a catapult's shot runs (<see cref="IMilitaryBuildingView.CatapultFireStamp"/> above 0)</param>
/// <param name="UnderConstruction">the building's own construction has work left (<see cref="IBuildingView.UnderConstruction"/>)</param>
/// <param name="Buffs">its buff tests (<see cref="IBuildingBuffsView.BuffsOf"/>), which start and stop its buff effects</param>
[ModApi(Since = "0.3")]
public readonly record struct BuildingRenderInputs(
    MapPos EntranceFlag,
    bool Occupied,
    bool TerritoryActive,
    int FlagSoldiers,
    int SoldierKind,
    int Zone,
    bool CatapultFiring,
    bool UnderConstruction,
    BuildingBuffState Buffs)
{
    /// <summary>
    /// What a building has before its first <see cref="BuildingRenderInputsChanged"/>, and what the presentation assumes for a
    /// new one: no entrance flag, not occupied, no active territory (zone −1), nothing firing, finished, no buff test that
    /// concerns it.
    /// </summary>
    public static BuildingRenderInputs None { get; } = new(MapPos.None, false, false, 0, 0, -1, false, false, default);
}

/// <summary>
/// A building's render inputs changed (docs/remake/sim-boundary.md §4.4, §5.1): emitted after the tick's systems (and at the
/// end of the world's build, and after the commands of a gap between two ticks) for every building whose
/// <see cref="BuildingRenderInputs"/> differ from those it last announced (a new building's from
/// <see cref="BuildingRenderInputs.None"/>). It reaches the tick record's consumers (the presentation,
/// <c>MatchContext.Events</c>), not the in-tick handlers (<see cref="World.On{T}"/>).
/// </summary>
/// <param name="Building">the building</param>
/// <param name="Inputs">its inputs at the end of the tick</param>
[ModApi(Since = "0.3")]
public sealed record BuildingRenderInputsChanged(EntityId Building, BuildingRenderInputs Inputs) : SimEvent;

/// <summary>
/// The stock of a construction site changed (docs/remake/sim-boundary.md §4.4, §5.1): the goods lying on the site, which its
/// material pile shows (the original's scaffold compares the stock's revision every frame,
/// <c>BuildingScaffold::RebuildIfSourceChanged</c> S 006d82f0, and reads the stock map, <c>BuildStacks</c> S 006d8240). Emitted
/// like <see cref="BuildingRenderInputsChanged"/>, for every building whose site stock differs from the one it last announced
/// (a new building's from the empty stock); a building that is not under construction, or is being upgraded, has none.
/// </summary>
/// <param name="Building">the building</param>
/// <param name="Stock">the goods with a count above 0 of the building's construction stock
/// (<see cref="IBuildingView.SiteStock"/>), in the stock map's order (ascending signed good id); a list of its own, never
/// changed afterwards</param>
[ModApi(Since = "0.3")]
public sealed record SiteStockChanged(EntityId Building, IReadOnlyList<(RegistryEntry Good, int Count)> Stock) : SimEvent;
