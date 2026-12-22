using Sadk.Engine;
using Core.Game.Military;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <summary>
/// Step 17: sacrifices (<c>NSacrifice::System</c>, 0xc60 bytes, vtable S 007f8690; quests-sacrifices-stats.md §2.2, §3.2, §4):
/// eight player records with the running sacrifices, cool-downs, research and modifier tables, the cinematic pause; and the
/// sacrifice part of the buildings (<c>ai::village::VillageSacrifice</c>, <see cref="Building.Sacrifice"/>), which the village
/// updates in its step and destroys with the building (<see cref="IVillageSacrifices"/>). The other systems read the modifier
/// tables through the queries here (properties-data.md §3.9): the village (production speed, worker pause, corn, mine food,
/// territory), the settlers (carrier and soldier speed), the military (peace time, armor, damage, archers, building armor),
/// the navy (ship speed).
/// <para>
/// The commands 0x20024..0x20028 are in <c>SacrificeCommands.cs</c>; the state machine of a building in
/// <c>SacrificeSystem.Building.cs</c>; start, removal, the modifier rebuild and the territory toggle in
/// <c>SacrificeSystem.Running.cs</c>; the one-shot effects in <c>SacrificeSystem.Effects.cs</c>; research in
/// <c>SacrificeSystem.Research.cs</c>; the views, the state and the Lua-facing queries in <c>SacrificeSystem.Views.cs</c>.
/// </para>
/// </summary>
[ModApi]
[SimSystem("core.game.sacrifices", After = "core.game.ai")]
public sealed partial class SacrificeSystem : SimSystem, IVillageSacrifices, IMilitarySacrifices
{
    readonly SacrificePlayerData[] players = Enumerable.Range(0, PlayerTable.SlotCount).Select(i => new SacrificePlayerData(i)).ToArray();
    readonly Dictionary<int, RegistryEntry?> definitions = new();

    /// <summary>
    /// +0x04: set by <c>Init</c> S 0065f4b0 at the set-up.
    /// </summary>
    public bool Initialized { get; private set; }

    /// <summary>
    /// +0x05: set while a cinematic plays; the update does nothing while it is set (<c>PauseForCinematic</c> S 0065f550).
    /// </summary>
    public bool Paused { get; private set; }

    /// <summary>
    /// +0x08: the logic tick at which the pause began.
    /// </summary>
    public int PauseStartTick { get; private set; }

    /// <summary>
    /// <c>NLogic::System +0xec</c> <c>cinematicActive</c> (logic-core.md §2.1): set by <c>nGame::System::BeginCinematic</c>
    /// S 00782b60, cleared by <c>EndCinematic</c> S 00782bb0, together with the sacrifice pause. <c>NVillage::Military::Update</c>,
    /// <c>NMilitary::Fight::Update</c> and <c>NSettlers::Livepoints::UpdateRegeneration</c> hold back part of their work while it
    /// is set. Saved in the sacrifices' record tail (the original does not save it, <see cref="SacrificeSystem"/>'s remarks).
    /// </summary>
    public bool CinematicActive { get; private set; }

    /// <summary>
    /// A player's record (<c>System + 0x20 + p · 0x188</c>).
    /// </summary>
    public SacrificePlayerData PlayerData(int player) => players[player];

    /// <summary>
    /// <c>NSacrifice::System::Init</c> S 0065f4b0 (from <c>InitSubsystems</c> S 00527f70): the eight records bound to their
    /// indices (<c>SacrificePlayerData::Init</c>: <c>hasPlayer</c>, the handle, the research's and the dependencies' player).
    /// </summary>
    public override void Start(MatchSetup setup)
    {
        foreach (var p in players)
        {
            p.HasPlayer = true;
            p.PlayerHandle = p.PlayerIndex;
            p.Research.HasPlayer = true;
            p.Research.PlayerIndex = p.PlayerIndex;
            p.DependenciesHasPlayer = true;
            p.DependenciesPlayer = p.PlayerIndex;
            p.Initialized = true;
        }
        Initialized = true;
        // the systems beside the sacrifices: the village, and the named services of the map script and the navy (null: none)
        Village = World.TryGetSystem<VillageSystem>(out var village) ? village : null;
        scriptSide = World.Service<ISacrificeScript>();
        navySide = World.Service<ISacrificeNavy>();
    }

    /// <summary>
    /// <c>NSacrifice::System::Update</c> S 0065f4f0: nothing while paused; else <c>SacrificePlayerTable::UpdateAll</c> S 00662f80,
    /// players 0..7, each <c>SacrificePlayerData::Update</c> S 00662c50: (a) its running sacrifices in list order, the one-shot
    /// effects and then the expiry (<see cref="UpdateSacrifices"/>); (b) the finished cool-downs erased
    /// (<see cref="RemoveExpiredRegenerations"/>); (c) the research completed (<see cref="UpdateResearch"/>).
    /// </summary>
    public override void Update()
    {
        if (Paused) return;
        foreach (var p in players)
        {
            UpdateSacrifices(p);
            RemoveExpiredRegenerations(p);
            UpdateResearch(p);
        }
    }

    /// <summary>
    /// The cinematic's start (<c>nGame::System::BeginCinematic</c> S 00782b60): <see cref="CinematicActive"/> set and
    /// <c>PauseForCinematic</c> S 0065f550 (<see cref="Paused"/>, the pause's start tick); the whole pair is
    /// <see cref="MapScript.GameCinematic"/>.
    /// </summary>
    public void BeginCinematic()
    {
        CinematicActive = true;
        Paused = true;
        PauseStartTick = World.Tick;
    }

    /// <summary>
    /// The cinematic's end (<c>EndCinematic</c> S 00782bb0): <see cref="CinematicActive"/> cleared and <c>ResumeAfterCinematic</c>
    /// S 0065f610: the pause cleared, and every running sacrifice of every player shifted by the pause's length
    /// (<c>ShiftStartTicks</c> S 00661ff0). Cool-downs and research are not shifted: they kept counting game ticks.
    /// </summary>
    public void EndCinematic()
    {
        CinematicActive = false;
        Paused = false;
        int shift = unchecked(World.Tick - PauseStartTick);
        foreach (var p in players)
            foreach (var s in p.Sacrifices) s.StartTick = unchecked(s.StartTick + shift);
    }

    /// <summary>
    /// The sacrifice definition with an original id, or null (<c>PropertiesDb::GetSacrificeProperty</c>).
    /// </summary>
    public RegistryEntry? Definition(int id)
    {
        if (definitions.TryGetValue(id, out var e)) return e;
        e = World.Registry is { } r && r.TryGetById(BaseKinds.Sacrifice, id, out var found) && found.Definition is SacrificeDef ? found : null;
        definitions[id] = e;
        return e;
    }

    static SacrificeDef DefOf(RegistryEntry e) => (SacrificeDef)e.Definition;

    VillageSystem? Village { get; set; }

    ISacrificeScript? scriptSide;
    ISacrificeNavy? navySide;

    PlayerTable Players => World.System<PlayerTable>();

    bool HasEnemy(int player) => Players.HasEnemyOf(player);

    /// <summary>
    /// The owner has a player it may aim the sacrifice at: with core.game's <c>sacrifice.targets</c> alone the original's
    /// <c>PlayerTable::HasEnemyOf</c> S 005bdf30; while a mod layers the rule, an active player slot the rule allows.
    /// </summary>
    public bool HasTarget(int owner, RegistryEntry entry, SacrificeDef def)
    {
        if (TargetRule is not { } rule) return HasEnemy(owner);
        var table = Players;
        if (!PlayerTable.IsSlot(owner)) return false;
        var me = table[owner];
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (table[i].Active && rule.MayTarget(new SacrificeTargetQuery(entry, def, owner, i, table[i].IsEnemyOf(me)))) return true;
        return false;
    }

    /// <summary>
    /// Whether the owner may aim the sacrifice at <paramref name="candidate"/> (<c>sacrifice.targets</c>,
    /// <see cref="ISacrificeTargetRule"/>): core.game's answer (<see cref="CoreGameSacrificeTargets.Original"/>) unless a mod
    /// layers the rule; false for a candidate or an owner that is no player slot.
    /// </summary>
    public bool MayTarget(int owner, RegistryEntry entry, int candidate)
    {
        if (!PlayerTable.IsSlot(owner) || !PlayerTable.IsSlot(candidate) || DefOf(entry) is not { } def) return false;
        var table = Players;
        bool enemy = table[candidate].IsEnemyOf(table[owner]);
        return TargetRule is { } rule ? rule.MayTarget(new SacrificeTargetQuery(entry, def, owner, candidate, enemy))
            : CoreGameSacrificeTargets.Original(def, owner, candidate, enemy);
    }

    ISacrificeTargetRule? targetRule;
    bool targetRuleResolved;

    /// <summary>
    /// The match's <c>sacrifice.targets</c> while a mod layers it (<see cref="ISacrificeTargetRule"/>), null with core.game's
    /// alone (the checks compute the original's answers then).
    /// </summary>
    public ISacrificeTargetRule? TargetRule
    {
        get
        {
            if (!targetRuleResolved)
            {
                var slot = World.Rules.Slot<ISacrificeTargetRule>();
                targetRule = slot.IsBase ? null : slot.Top;
                targetRuleResolved = true;
            }
            return targetRule;
        }
    }

    ISacrificeOrderRule? orderRule;
    ISacrificeStartRule? startRule;
    ISacrificeAbortRule? abortRule;
    ISacrificeResearchRule? researchRule;

    /// <summary>
    /// The match's <c>sacrifice.order</c> rule (<see cref="CheckCanOrder"/>), core.game's <see cref="CoreGameSacrificeOrder"/>
    /// unless a mod layers it.
    /// </summary>
    public ISacrificeOrderRule OrderRule => orderRule ??= World.Rules.TryGet<ISacrificeOrderRule>(out var r) ? r : new CoreGameSacrificeOrder();

    /// <summary>
    /// The match's <c>sacrifice.start</c> rule (<see cref="CheckCanStart"/>), core.game's <see cref="CoreGameSacrificeStart"/>
    /// unless a mod layers it.
    /// </summary>
    public ISacrificeStartRule StartRule => startRule ??= World.Rules.TryGet<ISacrificeStartRule>(out var r) ? r : new CoreGameSacrificeStart();

    /// <summary>
    /// The match's <c>sacrifice.abort</c> rule (<see cref="AbortOrCancelBlockReason"/>), core.game's
    /// <see cref="CoreGameSacrificeAbort"/> unless a mod layers it.
    /// </summary>
    public ISacrificeAbortRule AbortRule => abortRule ??= World.Rules.TryGet<ISacrificeAbortRule>(out var r) ? r : new CoreGameSacrificeAbort();

    /// <summary>
    /// The match's <c>sacrifice.research</c> rule (<see cref="ResearchState"/>), core.game's
    /// <see cref="CoreGameSacrificeResearch"/> unless a mod layers it.
    /// </summary>
    public ISacrificeResearchRule ResearchRule => researchRule ??= World.Rules.TryGet<ISacrificeResearchRule>(out var r) ? r : new CoreGameSacrificeResearch();

    /// <summary>
    /// The text key the check's rule names for a refusal code of a mod's own (above 100: <see cref="ISacrificeOrderRule.RefusalText"/>
    /// and its siblings), null for the original's codes, whatever a layer answers for them, and for a code its rule names none
    /// for. The commands refuse with it (<see cref="Sadk.Engine.Simulation.CommandResult.Text"/>) and the interface shows it
    /// (<see cref="ISacrificesView.RefusalText"/>), so both say the same.
    /// </summary>
    public string? RefusalText(SacrificeCheck check, int code) => code <= 100 ? null : check switch
    {
        SacrificeCheck.Order => OrderRule.RefusalText(code),
        SacrificeCheck.Start => StartRule.RefusalText(code),
        SacrificeCheck.Abort => AbortRule.RefusalText(code),
        _ => ResearchRule.RefusalText(code),
    };

    // ---- the modifier queries (properties-data.md §3.9): every reader indexes the table of the acting unit's or building's owner

    /// <summary>
    /// A player's modifier table; a neutral, read-only one (<see cref="SacrificeModifiers.ReadOnly"/>) for an index that is
    /// not a slot.
    /// </summary>
    public SacrificeModifiers Modifiers(int player)
    {
        var kinds = ModifierKinds;
        return PlayerTable.IsSlot(player) ? players[player].Modifiers : neutral ??= new SacrificeModifiers(-1, kinds, readOnly: true);
    }

    // the world's read-only table of the indexes that are no slot
    SacrificeModifiers? neutral;
    SacrificeModifierSet? modifierKinds;

    /// <summary>
    /// The sacrifice modifiers of the match (<see cref="ISacrificeModifier"/>, resolved once): the original's fifteen types
    /// and a mod's after them, the order of every table's arrays.
    /// </summary>
    public SacrificeModifierSet ModifierKinds => modifierKinds ?? BindModifierKinds();

    SacrificeModifierSet BindModifierKinds()
    {
        var kinds = modifierKinds = SacrificeModifierSet.Resolve(World.Named);
        foreach (var p in players) p.Modifiers.Bind(kinds);
        return kinds;
    }

    /// <summary>
    /// <see cref="ISacrificesView.ModifiersVersion"/>: the sum of the modifier tables' write counts
    /// (<see cref="SacrificeModifiers.Version"/>). It changes whenever a table is written, so the announcements after a tick
    /// compare what the tables feed (the settlers' speed effect, the buildings' buffs, a worker's animation speed) again.
    /// Presentation bookkeeping: neither saved nor hashed.
    /// </summary>
    public int ModifiersVersion
    {
        get
        {
            _ = ModifierKinds;
            int v = 0;
            foreach (var p in players) v += p.Modifiers.Version;
            return v;
        }
    }

    /// <summary>
    /// <c>effective[4]</c> (<c>Effect_ProductionSpeed</c>, S 00663390).
    /// </summary>
    public float ProductionSpeedFactor(int player) => Modifiers(player).Effective(ModifierKinds.ProductionSpeed);

    /// <summary>
    /// <c>effective[13]</c> (<c>Effect_WorkerPause</c>, S 00663410).
    /// </summary>
    public float WorkerPauseFactor(int player) => Modifiers(player).Effective(ModifierKinds.WorkerPause);

    /// <summary>
    /// <c>flags[12]</c> (<c>Effect_CornDoubleProduction</c>, S 00663450).
    /// </summary>
    public int CornDoublingFlag(int player) => Modifiers(player).Flag(ModifierKinds.CornDoubleProduction);

    /// <summary>
    /// <c>flags[7]</c> (<c>Effect_MinerNeedNoFood</c>, S 00663430).
    /// </summary>
    public int MinerNeedNoFoodFlag(int player) => Modifiers(player).Flag(ModifierKinds.MinerNeedNoFood);

    /// <summary>
    /// <c>flags[14]</c> (<c>Effect_ExpandTerritory</c>, S 006634d0).
    /// </summary>
    public int TerritoryBonus(int player) => Modifiers(player).Flag(ModifierKinds.ExpandTerritory);

    /// <summary>
    /// <c>SacrificeModifiers::GetScaledValueForUnitKind</c> S 00663310 without the base speed: <c>effective[1]</c> for a carrier
    /// (settler type 2), <c>effective[8]</c> for a soldier (3), 1.0 for the others.
    /// </summary>
    public float SettlerSpeedFactor(int player, SettlerType type) => type switch
    {
        SettlerType.Carrier => Modifiers(player).Effective(ModifierKinds.CarrierSpeed),
        SettlerType.Soldier => Modifiers(player).Effective(ModifierKinds.SoldierSpeed),
        _ => 1f,
    };

    /// <summary>
    /// <c>flags[10] &gt; 0</c> (<c>Effect_PeaceTime</c>, S 00663440): the player is in peace time. Read by
    /// <c>NVillage::Military::GetAttackTargetState</c> (attack target state 5), <c>NMilitary::Attack::GetAttackAvailability</c>
    /// and <c>NMilitary::Fight::Update</c> (military.md §3.5, §3.6).
    /// </summary>
    public bool IsPeaceTime(int player) => Modifiers(player).Flag(ModifierKinds.PeaceTime) > 0;

    /// <summary>
    /// <c>effective[2]</c> (<c>Effect_SoldierArmor</c>, S 00663370): armor = round(<c>armor</c> × factor).
    /// </summary>
    public float SoldierArmorFactor(int player) => Modifiers(player).Effective(ModifierKinds.SoldierArmor);

    /// <summary>
    /// <c>ownBonus[3]</c> (<c>Effect_SoldierDamage</c>, S 00663610, S 006632b0): damage = round(<c>hitDamage</c> × bonus). The
    /// <b>own bonus</b>, not the effective factor: the hostile divisor of type 3 is not read.
    /// </summary>
    public float SoldierDamageFactor(int player) => Modifiers(player).OwnBonus(ModifierKinds.SoldierDamage);

    /// <summary>
    /// <c>effective[5]</c> (<c>Effect_ArcherAttackSpeed</c>, S 006633b0): strike length = trunc(<c>attackTime</c> × factor) for
    /// bow soldiers.
    /// </summary>
    public float ArcherAttackSpeedFactor(int player) => Modifiers(player).Effective(ModifierKinds.ArcherAttackSpeed);

    /// <summary>
    /// <c>effective[6]</c> (<c>Effect_ArcherHitChance</c>, S 006633d0): threshold' = threshold − trunc(factor × 100) + 100.
    /// </summary>
    public float ArcherHitChanceFactor(int player) => Modifiers(player).Effective(ModifierKinds.ArcherHitChance);

    /// <summary>
    /// <c>effective[9]</c> (<c>Effect_ShipSpeed</c>, S 006632d0).
    /// </summary>
    public float ShipSpeedFactor(int player) => Modifiers(player).Effective(ModifierKinds.ShipSpeed);

    /// <summary>
    /// <c>effective[11]</c> (<c>Effect_BuildingArmor</c>, S 006633f0): catapult damage = trunc(v / factor).
    /// </summary>
    public float BuildingArmorFactor(int player) => Modifiers(player).Effective(ModifierKinds.BuildingArmor);
}
