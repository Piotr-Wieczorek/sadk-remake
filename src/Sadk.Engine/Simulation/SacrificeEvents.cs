using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What happened to the sacrifice of a building (sim-boundary.md §5.1, one-shot group; the original's callback slots
/// +0xa0..+0xb4, quests-sacrifices-stats.md §9): the scene's effect movies at the sacrifice building, the buffs on the
/// owner's settlers and buildings, the HUD's sacrifice bar.
/// </summary>
[ModApi]
public enum SacrificeStateKind : byte
{
    /// <summary>
    /// A sacrifice was ordered at the building (slot +0xb0, <c>VillageSacrifice::Order</c> S 00561410).
    /// </summary>
    Ordered = 0,

    /// <summary>
    /// The order ended: the sacrifice starts or the order is cancelled (slot +0xb4, <c>VillageSacrifice::Start</c> S 005615e0,
    /// <c>CancelOrder</c> S 00560e80).
    /// </summary>
    OrderEnded = 1,

    /// <summary>
    /// A sacrifice started at the building (slot +0xa0, <c>SacrificePlayerData::StartSacrifice</c> S 006624f0); also raised
    /// again for every running sacrifice after a load.
    /// </summary>
    Started = 2,

    /// <summary>
    /// A running sacrifice ended: expired, aborted or its building gone (slot +0xa4, <c>RemoveSacrifice</c> S 006620a0).
    /// </summary>
    Removed = 3,

    /// <summary>
    /// A research started in the building (slot +0xa8, <c>SacrificeResearch::Start</c> S 0065fae0).
    /// </summary>
    ResearchStarted = 4,

    /// <summary>
    /// The research of the building completed or was cancelled (slot +0xac, <c>SacrificeResearch::Complete</c> S 0065fde0,
    /// <c>Cancel</c> S 0065fbd0).
    /// </summary>
    ResearchEnded = 5,
}

/// <summary>
/// The sacrifice of a building changed (sim-boundary.md §5.1: <c>SacrificeState(building, state)</c>). <c>Sacrifice</c> is
/// the running sacrifice's id for <see cref="SacrificeStateKind.Started"/> and <see cref="SacrificeStateKind.Removed"/>,
/// else <see cref="EntityId.None"/>; <c>Definition</c> the sacrifice definition concerned (the one being researched for the
/// research states); <c>Owner</c> and <c>Target</c> the players (the target only for a started or removed sacrifice, else
/// −1); <c>RemainingTicks</c> the ticks a started sacrifice has left when it is announced (<c>Sacrifice::GetRemainingTicks</c>
/// S 00660070: its duration at its start, less for one announced again after a load, which its effect's start is back-dated
/// by), −1 for the other states and when the sender gives none (then: the definition's duration).
/// </summary>
[ModApi]
public sealed record SacrificeState(EntityId Building, SacrificeStateKind State) : SimEvent
{
    public EntityId Sacrifice { get; init; } = EntityId.None;
    public RegistryEntry? Definition { get; init; }
    public int Owner { get; init; } = -1;
    public int Target { get; init; } = -1;
    public int RemainingTicks { get; init; } = -1;
}

/// <summary>
/// The four one-shot effects the scene shows on a subject (callback slots +0xb8..+0xc4, quests-sacrifices-stats.md §3.2.7).
/// </summary>
[ModApi]
public enum SacrificeEffectKind : byte
{
    /// <summary>
    /// A ship of the target is scheduled to sink (slot +0xb8, <c>FunctionDestroyShips</c> S 00660360); the subject is the ship.
    /// </summary>
    SinkShip = 0,

    /// <summary>
    /// A soldier of the owner is healed (slot +0xbc, <c>FunctionSoldierHeal</c> S 00660270); the subject is the soldier.
    /// </summary>
    HealUnit = 1,

    /// <summary>
    /// A harbour is revealed (slot +0xc0, <c>FunctionExploreHarbors</c> S 00660100); the subject is the harbour, the cell its
    /// position.
    /// </summary>
    RevealNavyObject = 2,

    /// <summary>
    /// A building of the target is revealed (slot +0xc4, <c>FunctionExploreEnemy</c> S 00660190); the subject is the
    /// building.
    /// </summary>
    RevealBuilding = 3,
}

/// <summary>
/// A one-shot sacrifice effect acted on a subject (sim-boundary.md §5.1: <c>SacrificeEffect(kind, subject)</c>; named apart from the definition's
/// <see cref="Sadk.Engine.Content.SacrificeEffect"/>), emitted
/// before the effect itself, as the original raises its callback first. <c>Sacrifice</c> is the running sacrifice, <c>Owner</c>
/// its owner, <c>Cell</c> where the scene plays the effect, <c>Definition</c> the running sacrifice's definition (whose
/// <c>buffGfxName</c> names the effect), null when the sender gives none.
/// </summary>
[ModApi]
public sealed record SacrificeEffectApplied(SacrificeEffectKind Kind, EntityId Subject) : SimEvent
{
    public EntityId Sacrifice { get; init; } = EntityId.None;
    public int Owner { get; init; } = -1;
    public MapPos Cell { get; init; } = MapPos.None;
    public RegistryEntry? Definition { get; init; }
}

/// <summary>
/// One running sacrifice as the presentation and the panels read it (quests-sacrifices-stats.md §2.2, <c>Sacrifice</c>
/// 0x58): its id, building, owner, target, definition, start tick and the timing values the HUD's sacrifice bar shows.
/// </summary>
/// <param name="Id">the unique id (<c>NLogic::Unique</c>, +0x08)</param>
/// <param name="Building">the building it was started at, <see cref="EntityId.None"/> once the building is gone</param>
/// <param name="Owner">the player who owns it</param>
/// <param name="Target">the player whose modifier table it changes</param>
/// <param name="Definition">the sacrifice definition</param>
/// <param name="StartTick">the logic tick of the start (shifted forward after a cinematic)</param>
/// <param name="Progress"><c>Sacrifice::GetProgress</c> S 00660090: elapsed over duration, float32</param>
/// <param name="RemainingTicks"><c>Sacrifice::GetRemainingTicks</c> S 00660070</param>
[ModApi]
public sealed record RunningSacrificeInfo(EntityId Id, EntityId Building, int Owner, int Target, RegistryEntry Definition, int StartTick,
    float Progress, int RemainingTicks);

/// <summary>
/// The four checks of a sacrifice building (quests-sacrifices-stats.md §3.2), each a rule of core.game
/// (<see cref="ISacrificesView.RefusalText"/>).
/// </summary>
[ModApi(Since = "0.4")]
public enum SacrificeCheck : byte
{
    /// <summary><c>VillageSacrifice::CheckCanOrder</c> S 00561240, the rule <c>sacrifice.order</c>.</summary>
    Order,

    /// <summary><c>VillageSacrifice::CheckCanStart</c> S 00560f20, the rule <c>sacrifice.start</c>.</summary>
    Start,

    /// <summary><c>VillageSacrifice::GetAbortOrCancelBlockReason</c> S 00560ed0, the rule <c>sacrifice.abort</c>.</summary>
    Abort,

    /// <summary><c>VillageSacrifice::GetResearchState</c> S 005610c0, the rule <c>sacrifice.research</c>.</summary>
    Research,
}

/// <summary>
/// What the presentation and the panels read of the sacrifices (sim-boundary.md §6.1): the running sacrifices, the
/// cool-downs and the research of a player, the modifier tables, and the state of a sacrifice building with the check codes
/// of its buttons (quests-sacrifices-stats.md §3.2; ingame-ui.md §3.8.9). Valid between two advances of the tick driver.
/// </summary>
[ModApi]
[ReadModel.Streamed(typeof(SacrificeState), typeof(SacrificeEffectApplied))]
[ReadModel.Asked]
public interface ISacrificesView
{
    /// <summary>
    /// A number that changes whenever an answer of <see cref="Effective"/> or <see cref="Flag"/> changes, for any player: the
    /// modifier tables' write count. What is drawn from those answers (a building's buffs) is compared again after a tick only when
    /// this number differs from the last one, so a view counts every change of what it answers; a view that answers from core.game's
    /// tables and adds its own passes their number on and adds its own count. Presentation bookkeeping: neither saved nor hashed.
    /// With <see cref="World.CheckRenderInputMarks"/> a changed buff without a changed number throws.
    /// </summary>
    int ModifiersVersion { get; }

    /// <summary>
    /// The running sacrifices a player owns, in start order (<c>SacrificePlayerData +0x00</c>).
    /// </summary>
    IReadOnlyList<RunningSacrificeInfo> RunningOf(int player);

    /// <summary>
    /// The sacrifices aimed at a player from the other players' records (<c>CollectIncomingSacrifices</c> S 00662c70), players
    /// 0..7, each in start order.
    /// </summary>
    IReadOnlyList<RunningSacrificeInfo> IncomingOf(int player);

    /// <summary>
    /// The definitions a player is cooling down, ascending by original id, with their progress
    /// (<c>float(tick − start) / float(regenerationDelay)</c>, S 006626a0).
    /// </summary>
    IReadOnlyList<(RegistryEntry Definition, float Progress)> CooldownsOf(int player);

    /// <summary>
    /// A player's running research: its definition, building and progress (S 0065fb40); null when none runs.
    /// </summary>
    (RegistryEntry Definition, EntityId Building, float Progress)? ResearchOf(int player);

    /// <summary>
    /// The definitions a player is offered at a sacrifice building (<c>nMenu::InfoBoxSacrificeSelect::Update</c> S 00637340;
    /// quests-sacrifices-stats.md §3.2.1): the map's list for the tribe id of the player (<c>MapInfo +0x204</c>), then every key of
    /// the player's lock map 2 in ascending id; an id in both appears twice. Ids the registry does not hold are left out.
    /// </summary>
    IReadOnlyList<RegistryEntry> Offers(int player);

    /// <summary>
    /// Whether a player has researched a definition (<c>SacrificeResearch +0x00</c>).
    /// </summary>
    bool IsResearched(int player, RegistryEntry definition);

    /// <summary>
    /// The state of a sacrifice building (<c>VillageSacrifice +0x04</c>: 0 spent, 1 running, 2 ready, 3 ordered), its ordered
    /// or running definition and the delivered fraction of an order (S 005613a0); null for a building that is not one.
    /// </summary>
    (int State, RegistryEntry? Definition, float Delivered)? BuildingState(EntityId building);

    /// <summary>
    /// <c>VillageSacrifice::CheckCanOrder</c> S 00561240 for a definition: 0 when it can be ordered, else the first failing code
    /// (1 not ready, 5 research here, 4 needs research, 7 cooling down, 3 dependency, 2 no enemy, 6 locked); −1 for a building
    /// that is not a sacrifice building.
    /// </summary>
    int CheckCanOrder(EntityId building, RegistryEntry definition);

    /// <summary>
    /// <c>VillageSacrifice::CheckCanStart</c> S 00560f20: 0 when the ordered sacrifice can start, else the code (1..8).
    /// </summary>
    int CheckCanStart(EntityId building);

    /// <summary>
    /// <c>VillageSacrifice::GetAbortOrCancelBlockReason</c> S 00560ed0: 0 when the abort or cancel action is allowed.
    /// </summary>
    int AbortOrCancelBlockReason(EntityId building);

    /// <summary>
    /// <c>VillageSacrifice::GetResearchState</c> S 005610c0: 2 needs no research, 1 the owner's research runs, 3 researched,
    /// 0 can be started.
    /// </summary>
    int ResearchState(EntityId building, RegistryEntry definition);

    /// <summary>
    /// The text key of a refusal of a mod's own (a code above 100) that the check's rule names (core.game's
    /// <c>sacrifice.order</c>, <c>sacrifice.start</c>, <c>sacrifice.abort</c>, <c>sacrifice.research</c>): what the commands
    /// refuse with (<see cref="CommandResult.Text"/>) and what the interface shows for the code. Null for the original's codes
    /// (their texts are the layouts') and for a code the rule names no text for.
    /// </summary>
    [ModApi(Since = "0.4")]
    string? RefusalText(SacrificeCheck check, int code) => null;

    /// <summary>
    /// The modifier table of a player (<c>SacrificeModifiers</c>, properties-data.md §3.9): <c>effective[type]</c> for the factor
    /// types and <c>flags[type]</c> for the flag types, indexed by effect type 0..14.
    /// </summary>
    float Effective(int player, int type);

    /// <summary>
    /// <c>flags[type]</c> of a player's modifier table.
    /// </summary>
    int Flag(int player, int type);

    /// <summary>
    /// The sacrifice system is paused (<c>NSacrifice::System +0x05</c>, set while a cinematic plays,
    /// <c>PauseForCinematic</c> S 0065f550): the HUD's sacrifice bar then shows <c>!paused</c> instead of a running sacrifice's
    /// time (<c>SacrificePanel::UpdateSacrificeButtons</c> S 0062596d).
    /// </summary>
    bool Paused => false;

    /// <summary>
    /// The village's sacrifice buildings of every player in the village's order (<c>NVillage::System +0x9c</c>
    /// <c>sacrificeBuildings</c>, the buildings of working mode 9 in insertion order), as the HUD's sacrifice bar walks them
    /// (<c>SacrificePanel::AssignOwnSacrificeBuildings</c> S 00624c90).
    /// </summary>
    IReadOnlyList<EntityId> SacrificeBuildings => Array.Empty<EntityId>();

    /// <summary>
    /// The running sacrifice a sacrifice building refers to (<c>VillageSacrifice +0x18</c>, a <c>ReferenceSacrifice</c> looked up
    /// with <c>NSacrifice::System::FindSacrifice</c> S 0065f570); null when it refers to none or that sacrifice is gone.
    /// </summary>
    RunningSacrificeInfo? ActiveAt(EntityId building) => null;
}
