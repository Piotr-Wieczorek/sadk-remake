using Core.Game.AI.Construction;
using Core.Game.AI.Needs;
using Core.Game.AI.Streets;
using Core.Game.Net;
using Sadk.Engine;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <summary>
/// The computer players' rules a mod changes (docs/remake/mods.md §14.4, round 2): what a good is worth to build
/// (<c>ai.goodPriority</c>) and which type builds it (<c>ai.producer</c>); the attack decision and the strength estimate are
/// the military half's (<see cref="Military.AiMilitarySystem.AttackRule"/>, <see cref="Military.AiMilitarySystem.StrengthRule"/>).
/// </summary>
public sealed partial class ComputerPlayerSystem
{
    IAiGoodPriorityRule? goodPriorityRule;
    IAiProducerRule? producerRule;

    /// <summary>
    /// The world's <c>ai.goodPriority</c> rule (<see cref="IAiGoodPriorityRule"/>).
    /// </summary>
    [ModApi]
    public IAiGoodPriorityRule GoodPriorityRule => goodPriorityRule ??=
        World.Rules.TryGet<IAiGoodPriorityRule>(out var r) ? r : OriginalAiGoodPriority.Instance;

    /// <summary>
    /// The world's <c>ai.producer</c> rule (<see cref="IAiProducerRule"/>).
    /// </summary>
    [ModApi]
    public IAiProducerRule ProducerRule => producerRule ??=
        World.Rules.TryGet<IAiProducerRule>(out var r) ? r : OriginalAiProducer.Instance;

    // ai.siteScore, ai.streetKind and the pure rules of mod-surface.md A8, held only while a mod layers them (asked once per world)
    IAiSiteScoreRule? siteScoreRule;
    IAiStreetKindRule? streetKindRule;
    Expansion.IAiMilitaryRankingRule? militaryRankingRule;
    Expansion.IAiSiteRankRule? siteRankRule;
    Military.IAiSoldierKindRule? soldierKindRule;
    IAiConstructionScoreRule? constructionScoreRule;
    bool siteRulesResolved;

    void ResolveSiteRules()
    {
        if (siteRulesResolved) return;
        siteScoreRule = Layered<IAiSiteScoreRule>();
        streetKindRule = Layered<IAiStreetKindRule>();
        militaryRankingRule = Layered<Expansion.IAiMilitaryRankingRule>();
        siteRankRule = Layered<Expansion.IAiSiteRankRule>();
        soldierKindRule = Layered<Military.IAiSoldierKindRule>();
        constructionScoreRule = Layered<IAiConstructionScoreRule>();
        siteRulesResolved = true;
    }

    Needs.IAiBuildOrder? buildOrderPiece;
    Military.IAiAttackTargeting? attackTargetingPiece;
    Sacrifices.IAiSacrificePolicy? sacrificePolicyPiece;
    bool piecesResolved;

    // the named pieces of mod-surface.md A5..A7, held only while a mod registers its own under the base name (asked once per world)
    void ResolvePieces()
    {
        if (piecesResolved) return;
        buildOrderPiece = ModsPiece<Needs.IAiBuildOrder, Needs.AiBuildOrder>(Needs.AiBuildOrderNames.Registry, Needs.AiBuildOrderNames.BuildOrder);
        attackTargetingPiece = ModsPiece<Military.IAiAttackTargeting, Military.AiAttackTargeting>(Military.AiAttackTargetingNames.Registry,
            Military.AiAttackTargetingNames.AttackTargeting);
        sacrificePolicyPiece = ModsPiece<Sacrifices.IAiSacrificePolicy, Sacrifices.AiSacrificePolicy>(Sacrifices.AiSacrificePolicyNames.Registry,
            Sacrifices.AiSacrificePolicyNames.SacrificePolicy);
        piecesResolved = true;
    }

    TContract? ModsPiece<TContract, TBase>(string registry, string name) where TContract : class =>
        World.Named.TryGet<TContract>(registry, name, out var piece) && piece.GetType() != typeof(TBase) ? piece : null;

    /// <summary>
    /// The match's <c>ai.buildOrder</c> while a mod registers its own (<see cref="Needs.IAiBuildOrder"/>); null: the
    /// original's (<see cref="Needs.AiBuildOrder"/>'s statics).
    /// </summary>
    internal Needs.IAiBuildOrder? BuildOrderPiece { get { ResolvePieces(); return buildOrderPiece; } }

    /// <summary>
    /// The match's <c>ai.attackTargeting</c> while a mod registers its own (<see cref="Military.IAiAttackTargeting"/>); null:
    /// the original's loops.
    /// </summary>
    internal Military.IAiAttackTargeting? AttackTargetingPiece { get { ResolvePieces(); return attackTargetingPiece; } }

    /// <summary>
    /// The match's <c>ai.sacrificePolicy</c> while a mod registers its own (<see cref="Sacrifices.IAiSacrificePolicy"/>); null:
    /// the original's (<see cref="Sacrifices.AiSacrificePolicy"/>'s statics).
    /// </summary>
    internal Sacrifices.IAiSacrificePolicy? SacrificePolicyPiece { get { ResolvePieces(); return sacrificePolicyPiece; } }

    T? Layered<T>() where T : class
    {
        var slot = World.Rules.Slot<T>();
        return slot.IsBase ? null : slot.Top;
    }

    /// <summary>
    /// The match's <c>ai.militaryRanking</c> while a mod layers it (<see cref="Expansion.IAiMilitaryRankingRule"/>); null: the
    /// original's key (<see cref="Expansion.CoreGameAiMilitaryRanking.Original"/>).
    /// </summary>
    internal Expansion.IAiMilitaryRankingRule? MilitaryRankingRule { get { ResolveSiteRules(); return militaryRankingRule; } }

    /// <summary>
    /// The match's <c>ai.siteRank</c> while a mod layers it (<see cref="Expansion.IAiSiteRankRule"/>); null: the original's sum.
    /// </summary>
    internal Expansion.IAiSiteRankRule? SiteRankRule { get { ResolveSiteRules(); return siteRankRule; } }

    /// <summary>
    /// The match's <c>ai.soldierKind</c> while a mod layers it (<see cref="Military.IAiSoldierKindRule"/>); null: the original's.
    /// </summary>
    internal Military.IAiSoldierKindRule? SoldierKindRule { get { ResolveSiteRules(); return soldierKindRule; } }

    /// <summary>
    /// The match's <c>ai.constructionScore</c> while a mod layers it (<see cref="IAiConstructionScoreRule"/>); null: the original's.
    /// </summary>
    internal IAiConstructionScoreRule? ConstructionScoreRule { get { ResolveSiteRules(); return constructionScoreRule; } }

    /// <summary>
    /// The score of a site for a building type in a computer player's eyes: the original's (<see cref="SiteScore.Score"/>,
    /// <c>ScoreSite</c> S 00534830), then the match's <c>ai.siteScore</c> while a mod layers it
    /// (<see cref="IAiSiteScoreRule"/>). The place search and the demolition ask it.
    /// </summary>
    [ModApi(Since = "0.4")]
    public float ScoreSite(int player, int type, MapPos cell)
    {
        float score = SiteScore.Score(this, player, type, cell);
        ResolveSiteRules();
        if (siteScoreRule is null || Data.Building(type)?.Entry is not { } entry) return score;
        return siteScoreRule.Score(new AiSiteScoreQuery(player, entry, cell, score));
    }

    /// <summary>
    /// The kind of street a computer player lays from <paramref name="from"/> to <paramref name="target"/> where its plan names
    /// <paramref name="type"/>: the plan's, or the match's <c>ai.streetKind</c> while a mod layers it
    /// (<see cref="IAiStreetKindRule"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public StreetType StreetKindFor(int player, MapPos from, MapPos target, StreetType type)
    {
        ResolveSiteRules();
        return streetKindRule is null ? type : streetKindRule.Kind(new AiStreetKindQuery(player, from, target, type));
    }

    IAiOrderOwner[]? orderOwners;

    /// <summary>
    /// The base game's order owners as the match registers them, in the order every computer player polls them
    /// (<see cref="AiOrderOwnerNames.Base"/>; a mod's piece under a base name wraps or replaces it); a player's own list adds its
    /// profile's after them (<see cref="ConstructionSystem.Owners"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public IReadOnlyList<IAiOrderOwner> BaseOrderOwners => OrderOwnerTable;

    internal IAiOrderOwner[] OrderOwnerTable => orderOwners ??= ResolveOrderOwners(World.Named);

    /// <summary>
    /// The first base order owners that are the construction system's own modules (<c>ConstructionSystem::Activate</c>
    /// S 00592a20 registers them; its load only while it is active).
    /// </summary>
    internal const int ConstructionOwnedOwners = 3;

    // the base nine by name, each the base class where the set registers none (a catalog built without core.game's registrations)
    static IAiOrderOwner[] ResolveOrderOwners(NamedImplementations named)
    {
        var table = new IAiOrderOwner[AiOrderOwnerNames.Base.Count];
        for (int i = 0; i < table.Length; i++)
            table[i] = named.TryGet<IAiOrderOwner>(AiOrderOwnerNames.Registry, AiOrderOwnerNames.Base[i], out var owner) ? owner : BaseOrderOwner(i);
        return table;
    }

    static IAiOrderOwner BaseOrderOwner(int i) => i switch
    {
        0 => new CoreGameForesterOrders(),
        1 => new CoreGameShipOrders(),
        2 => new CoreGameHunterOrders(),
        3 => new CoreGameNeedsOrders(),
        4 => new CoreGameDepotOrders(),
        5 => new CoreGameClearingOrders(),
        6 => new CoreGameMilitaryBuildingOrders(),
        7 => new CoreGameCatapultOrders(),
        _ => new CoreGameCasernOrders(),
    };

    /// <summary>
    /// The computer player of a slot, null for a slot outside 0..7 or one no computer plays (not activated).
    /// </summary>
    [ModApi]
    public AiPlayer? Of(int player) => PlayerTable.IsSlot(player) && player < players.Length && players[player].Active ? players[player] : null;
}

/// <summary>
/// The friendly forms of the computer players' operations (<see cref="ComputerPlayerSystem"/>, <see cref="AiPlayer"/>).
/// </summary>
[ModApi]
public static class ComputerPlayerExtensions
{
    /// <summary>
    /// The computer player of a slot (<see cref="ComputerPlayerSystem.Of"/>): null without one.
    /// </summary>
    public static AiPlayer? ComputerPlayer(this World world, int player) =>
        world.TryGetSystem<ComputerPlayerSystem>(out var ai) ? ai.Of(player) : null;

    /// <summary>
    /// The computer player wants a unit of the good (<see cref="AiPlayer.Want(int)"/>).
    /// </summary>
    public static AiNeed? Want(this AiPlayer ai, RegistryEntry good) => ai.Want(good.Id);

    /// <summary>
    /// The computer player wants a unit of the good (<see cref="AiPlayer.Want(int)"/>); null for a good outside the registry.
    /// </summary>
    public static AiNeed? Want(this AiPlayer ai, Sadk.Engine.Content.GoodDef good) => good.Entry is { } e ? ai.Want(e.Id) : null;
}

public sealed partial class AiPlayer
{
    /// <summary>
    /// The computer player wants one more unit of production of the good, as its build order asks for one
    /// (<c>NeedCreation::Update</c> S 0058d370: <c>Player::AddNeed</c> S 005841e0, the need attached to the player's first
    /// depot): the need is placed on a cell (<c>NeedsArrangement</c>), weighed by <c>ai.goodPriority</c> and, when it wins,
    /// built by the type <c>ai.producer</c> names, whose inputs become needs in turn. Inside a tick or a command only (it takes
    /// an id); null when the player is not active or has no needs enabled (<c>Player::SetNeedsEnabled</c>).
    /// </summary>
    [ModApi]
    public AiNeed? Want(int good)
    {
        if (!Active || !NeedsEnabled) return null;
        var depot = Buildings.Values.FirstOrDefault(b => b.IsDepot);
        var n = AddNeed(good);
        if (depot is not null) LinkBuildingNeed(depot, n);
        return n;
    }
}
