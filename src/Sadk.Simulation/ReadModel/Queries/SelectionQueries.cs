using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.ReadModel.Queries;

// The questions of the action panel and the selection (docs/remake/sim-boundary.md §4.4): each a record of plain data whose
// answer is one of the simulation's pure queries (§6.1), asked by the thread that holds the world between two ticks. A view the
// world lacks answers −1 (unavailable, as the panel showed it without the view).

/// <summary>
/// <c>Upgrade::GetBlockReason</c> S 005670c0 of a building (<see cref="IUpgradeQueries.GetUpgradeBlockReason"/>), −1 without the
/// village's queries.
/// </summary>
[ModApi]
public sealed record UpgradeBlockReason(EntityId Building) : IWorldQuery<int>
{
    public int Answer(IWorldView live) => live.View<IUpgradeQueries>()?.GetUpgradeBlockReason(Building) ?? -1;
}

/// <summary>
/// The building type a building is upgraded to (<see cref="IUpgradeQueries.GetUpgradeTarget"/>: the rule
/// <c>village.upgradeTarget</c>), null for none or without the village's queries.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record UpgradeTargetOf(EntityId Building) : IWorldQuery<RegistryEntry?>
{
    public RegistryEntry? Answer(IWorldView live) => live.View<IUpgradeQueries>()?.GetUpgradeTarget(Building);
}

/// <summary>
/// Why a flag cannot be removed (<see cref="IStreetNetQueries.GetRemoveBlockReason"/>), 0 when it can; −1 without the street
/// net's queries.
/// </summary>
[ModApi]
public sealed record FlagRemoveBlockReason(EntityId Flag) : IWorldQuery<int>
{
    public int Answer(IWorldView live) => live.View<IStreetNetQueries>()?.GetRemoveBlockReason(Flag) ?? -1;
}

/// <summary>
/// The sea route's three actions for a player (<c>RefreshAvailability</c> S 00623da0, cases 1..3): <c>GetAssignShipBlockReason</c>
/// S 005ba970, <c>HasActivePlayerExpeditionBool</c> S 005baa30, <c>GetFoundColonyBlockReason</c> S 005baa50.
/// </summary>
[ModApi]
public sealed record SeaRouteActions(EntityId Route, int Player) : IWorldQuery<SeaRouteActionCodes>
{
    public SeaRouteActionCodes Answer(IWorldView live) => live.View<INavyQueries>() is not { } navy
        ? new SeaRouteActionCodes(false, -1, false, -1)
        : new SeaRouteActionCodes(true, navy.AssignShipBlockReason(Route, Player), navy.HasActivePlayerExpedition(Route, Player),
            navy.FoundColonyBlockReason(Route, Player));
}

/// <summary>
/// The answer of <see cref="SeaRouteActions"/>; <c>Known</c> false without the navy's queries.
/// </summary>
[ModApi]
public readonly record struct SeaRouteActionCodes(bool Known, int AssignShip, bool ActiveExpedition, int FoundColony);

/// <summary>
/// <c>GetToggleSoldierKindBlockReason</c> S 0055fe50 of a military building, −1 without the military's queries.
/// </summary>
[ModApi]
public sealed record ToggleSoldierKindBlockReason(EntityId Building) : IWorldQuery<int>
{
    public int Answer(IWorldView live) => live.View<IMilitaryQueries>()?.ToggleSoldierKindBlockReason(Building) ?? -1;
}

/// <summary>
/// <c>Attack::GetAttackAvailability</c> S 005759f0 of a target for a player, −1 without the attack queries.
/// </summary>
[ModApi]
public sealed record AttackAvailability(int Player, EntityId Target) : IWorldQuery<int>
{
    public int Answer(IWorldView live) => live.View<IAttackQueries>()?.Availability(Player, Target) ?? -1;
}

/// <summary>
/// The attack slider's numbers for a target (<c>Military_GetMinAttackerFraction</c> S 00575f00, <c>Military_CountAttackersByKind</c>
/// S 00575fd0): the smallest fraction, the attackers at the whole force and at <c>Fraction</c>. <c>Known</c> false without the
/// attack queries or the target building.
/// </summary>
[ModApi]
public sealed record AttackerCounts(int Player, EntityId Target, float Fraction) : IWorldQuery<AttackerCountsAnswer>
{
    public AttackerCountsAnswer Answer(IWorldView live)
    {
        if (!live.TryGet<IBuildingView>(Target, out _) || live.View<IAttackQueries>() is not { } attack) return default;
        float min = attack.MinAttackerFraction(Player, Target);
        var all = attack.CountAttackersByKind(Player, Target, 1f, true);
        var at = attack.CountAttackersByKind(Player, Target, Math.Max(Fraction, min), true);
        return new AttackerCountsAnswer(true, min, all, at);
    }
}

/// <summary>
/// The answer of <see cref="AttackerCounts"/>.
/// </summary>
[ModApi]
public readonly record struct AttackerCountsAnswer(bool Known, float MinFraction, (int Sword, int Bow) All, (int Sword, int Bow) AtFraction);

/// <summary>
/// A sacrifice site's three actions (game-commands.md §5.1): whether its owner's research runs (S 005611b0), <c>CheckCanStart</c>
/// and <c>GetAbortOrCancelBlockReason</c>, with the site's state (its sacrifice's definition). <c>Known</c> false without the
/// sacrifices' view or the building.
/// </summary>
[ModApi]
public sealed record SacrificeActions(EntityId Building) : IWorldQuery<SacrificeActionCodes>
{
    public SacrificeActionCodes Answer(IWorldView live)
    {
        if (live.View<ISacrificesView>() is not { } view || !live.TryGet<IBuildingView>(Building, out var b)) return default;
        int start = view.CheckCanStart(Building), abort = view.AbortOrCancelBlockReason(Building);
        return new SacrificeActionCodes(true, view.ResearchOf(b.Owner) is not null, start, abort, view.BuildingState(Building)?.Definition)
        {
            StartText = view.RefusalText(SacrificeCheck.Start, start),
            AbortText = view.RefusalText(SacrificeCheck.Abort, abort),
        };
    }
}

/// <summary>
/// The answer of <see cref="SacrificeActions"/>.
/// </summary>
[ModApi]
public readonly record struct SacrificeActionCodes(bool Known, bool ResearchRuns, int CanStart, int AbortOrCancel, RegistryEntry? Definition)
{
    /// <summary>
    /// The text key of <see cref="CanStart"/> when it is a mod's own code with a text (<see cref="ISacrificesView.RefusalText"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? StartText { get; init; }

    /// <summary>
    /// The text key of <see cref="AbortOrCancel"/> when it is a mod's own code with a text.
    /// </summary>
    [ModApi(Since = "0.4")]
    public string? AbortText { get; init; }
}

/// <summary>
/// A sacrifice button of a site (<c>SacrificeButton::OnClicked</c> S 0062f390): <c>CheckCanOrder</c> and <c>GetResearchState</c>
/// of the definition; (−1, −1) without the sacrifices' view.
/// </summary>
[ModApi]
public sealed record SacrificeOrderCheck(EntityId Building, RegistryEntry Definition) : IWorldQuery<(int CanOrder, int Research)>
{
    public (int CanOrder, int Research) Answer(IWorldView live) => live.View<ISacrificesView>() is { } view
        ? (view.CheckCanOrder(Building, Definition), view.ResearchState(Building, Definition))
        : (-1, -1);
}

/// <summary>
/// A player's building of a type nearest to a cell (<see cref="IPlayerBuildingsView.NearestOfType"/>), none without the view.
/// </summary>
[ModApi]
public sealed record NearestBuilding(int Player, MapPos From, RegistryEntry Type, int MaxDistance, bool CompletedOnly) : IWorldQuery<EntityId>
{
    public EntityId Answer(IWorldView live) =>
        live.View<IPlayerBuildingsView>()?.NearestOfType(Player, From, Type, MaxDistance, CompletedOnly) ?? EntityId.None;
}

/// <summary>
/// <see cref="NearestBuilding"/> with the building's cell (<see cref="IEntityView.Cell"/>), for an interface that moves to the
/// building: none and no cell without one.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record NearestBuildingPlace(int Player, MapPos From, RegistryEntry Type, int MaxDistance, bool CompletedOnly)
    : IWorldQuery<(EntityId Id, MapPos Cell)>
{
    public (EntityId Id, MapPos Cell) Answer(IWorldView live)
    {
        var id = live.View<IPlayerBuildingsView>()?.NearestOfType(Player, From, Type, MaxDistance, CompletedOnly) ?? EntityId.None;
        return id.IsValid && live.TryGet<IBuildingView>(id, out var b) ? (id, b.Cell) : (EntityId.None, MapPos.None);
    }
}

/// <summary>
/// The types whose placement rules (mods.md §14.1) refuse a cell for a player (<see cref="IBuildingPlacementQueries.PlacementRulesAllow"/>,
/// the site check the place command asks): the build menu opened at the cell disables them. Only types with rules are asked.
/// </summary>
[ModApi]
public sealed record PlacementRulesRefuse(int Player, MapPos Cell, BuildingDef[] Types) : IWorldQuery<HashSet<BuildingDef>>
{
    public HashSet<BuildingDef> Answer(IWorldView live)
    {
        var refused = new HashSet<BuildingDef>();
        if (live.View<IBuildingPlacementQueries>() is not { } q || live.Map is not { } m || !m.InMap(Cell)) return refused;
        foreach (var t in Types)
            if (t.Placement.Rules.Count > 0 && !q.PlacementRulesAllow(Player, t, Cell)) refused.Add(t);
        return refused;
    }

    public bool Equals(PlacementRulesRefuse? other) =>
        other is not null && Player == other.Player && Cell == other.Cell && Types.AsSpan().SequenceEqual(other.Types);

    public override int GetHashCode() => HashCode.Combine(Player, Cell, Types.Length);
}
