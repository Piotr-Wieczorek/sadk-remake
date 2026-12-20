using Sadk.Engine;
using Core.Game.Logic;
using Core.Game.Military;
using Core.Game.Village.Kernels;
using Core.Game.Village.Orders;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.Village;

/// <remarks>
/// <para>
/// The components of a building that the economy uses (village-buildings.md §2.3): the depot's requests, the production, the
/// workers, the settler spawn, the good flags, the hit points, the military's destroy countdown, the search counters, the
/// resource links and the orders. Every component of the original is allocated for every building; here they are fields.
/// </para>
/// </remarks>
public sealed partial class Building
{
    readonly EntityId[] workerSlots = new EntityId[Workers.SlotCount];

    /// <summary>
    /// A building with empty components (<c>Building::ctor_Place</c> S 0055d980).
    /// </summary>
    public Building()
    {
        Requests = new WareRequests(this);
        Array.Fill(workerSlots, EntityId.None);
    }

    /// <summary>
    /// <c>Depot+0x44</c> <c>needGoods</c>: the open ware requests, one per unit, in filing order.
    /// </summary>
    public WareRequests Requests { get; }

    /// <summary>
    /// +0x48 <c>production</c> (<c>bEnabled</c>, <c>bCycleRunning</c>) and the latch +0xe8 <c>initialInputsRequested</c>.
    /// </summary>
    public ProductionState Production { get; } = new();

    /// <summary>
    /// The construction the builder, the site stock and the pause act on (<c>Building::GetEffectiveConstruction</c>
    /// S 0055bf90): the upgrade's while one runs (<see cref="Upgrade"/>), else the building's own.
    /// </summary>
    public ConstructionSite EffectiveConstruction => Upgrade.Active ? Upgrade.Site : Construction;

    /// <summary>
    /// +0x104 <c>upgrade</c> (<c>NVillage::Upgrade</c>): whether an upgrade runs, its target and its own construction.
    /// </summary>
    public Upgrade Upgrade { get; } = new();

    EntityId ownBuilder = EntityId.None;

    /// <summary>
    /// <c>Construction+0x30</c> <c>builderRef</c>: the builder bound to the effective construction (the upgrade's while one
    /// runs); none when no builder is bound.
    /// </summary>
    public EntityId Builder
    {
        get => Upgrade.Active ? Upgrade.Builder : ownBuilder;
        internal set
        {
            if (Upgrade.Active) Upgrade.Builder = value;
            else ownBuilder = value;
        }
    }

    /// <summary>
    /// The builder bound to the building's <b>own</b> construction (<c>Building+0x44</c> → +0x30).
    /// </summary>
    public EntityId OwnBuilder => ownBuilder;

    /// <summary>
    /// <c>Workers</c> +0x10: the ten worker slots; none in an empty slot. The workers fill the first <see cref="WorkerCount"/>
    /// slots in the order they came (<see cref="RemoveWorker"/> closes the hole it leaves).
    /// </summary>
    public IReadOnlyList<EntityId> WorkerSlots => workerSlots;

    /// <summary>
    /// <c>Workers+0x08</c> <c>workerCount</c>.
    /// </summary>
    public int WorkerCount { get; private set; }

    /// <summary>
    /// <c>Workers::AddWorker</c> S 0055b420: the first empty slot, the count up; nothing with all ten taken.
    /// [decision: closed — one side of the worker link; VillageSystem.LinkWorker sets both]
    /// </summary>
    internal bool AddWorker(EntityId settler)
    {
        int i = Array.IndexOf(workerSlots, EntityId.None);
        if (i < 0) return false;
        workerSlots[i] = settler;
        WorkerCount++;
        MarkRenderInputs();
        return true;
    }

    /// <summary>
    /// <c>Workers::RemoveWorker</c> S 0055b470: the settler's slot found, the count down; the later workers move down one slot.
    /// <para>
    /// [known] Fixes a bug of the original: S 0055b470 clears the slot where it is and leaves a hole, while its readers take
    /// the first slots for the workers: <c>Workers::HasArrivedWorker</c> S 0055b4d0 scans the first <c>workerCount</c> slots
    /// (a hole hides the last worker from <c>Building::IsOccupied</c> S 0055c400), the computer player's demolition test
    /// S 0058dae0 and the good balance read slot 0 (a hole there reads as a worker not at work), and <c>Workers::Load</c>
    /// S 0055b6f0 closes the holes, so a loaded or resynced game answered differently from the uninterrupted one. Compact
    /// slots keep the workers' order, so save and checksum, which write the occupied slots in order, are unchanged.
    /// </para>
    /// [decision: closed — one side of the worker link; VillageSystem.UnlinkWorker clears both]
    /// </summary>
    internal bool RemoveWorker(EntityId settler)
    {
        int i = Array.IndexOf(workerSlots, settler);
        if (i < 0 || !settler.IsValid) return false;
        Array.Copy(workerSlots, i + 1, workerSlots, i, workerSlots.Length - i - 1);
        workerSlots[^1] = EntityId.None;
        WorkerCount--;
        MarkRenderInputs();
        return true;
    }

    /// <summary>
    /// <c>SettlerSpawn+0x08</c> <c>spawnCooldown</c>: ticks until the building supplies the next settler order (10 after each
    /// settler it releases, S 00564360; counted down by the building's update). A mod may set it: the order system and the
    /// transport's settler spawn wait while it is above 0.
    /// </summary>
    public int SpawnCooldown { get; set; }

    /// <summary>
    /// <c>SettlerSpawn</c> <c>bBusy</c>: set while the building releases all its stored settlers (§3.11).
    /// </summary>
    public bool SpawnBusy { get; internal set; }

    /// <summary>
    /// <c>SettlerSpawn</c> <c>regenTimer</c>: +2 per tick, the healing step of stored soldiers above the regeneration rate.
    /// </summary>
    public int RegenTimer { get; internal set; }

    /// <summary>
    /// <c>SettlerSpawn+0x10</c>: the remembered life points of stocked soldiers below their health, per soldier good in signed
    /// good-id order (village-buildings.md §3.11).
    /// </summary>
    public SortedDictionary<RegistryEntry, List<int>> WoundedMemory { get; } = new(GoodOrder.Instance);

    /// <summary>
    /// +0xe4 <c>goodFlags</c>: the goods a storage building is asked to collect, in the signed good-id order (S 00562dd0).
    /// </summary>
    public SortedDictionary<RegistryEntry, bool> GoodFlags { get; } = new(GoodOrder.Instance);

    /// <summary>
    /// <c>Hitpoints+0x08</c>: the hit points; the type's <c>health</c> at placement.
    /// </summary>
    public int Hitpoints { get; internal set; }

    /// <summary>
    /// <c>Hitpoints+0x10</c> <c>lastRegenTick</c>: 0 from the constructor, not saved by the original (the remake's extension,
    /// <see cref="VillageRemakeStateSystem"/>).
    /// </summary>
    public int LastRegenTick { get; internal set; }

    /// <summary>
    /// <c>Hitpoints::GetRatio</c> S 0055b850: hit points over the type's <c>health</c> in float32; 1 for a type without.
    /// </summary>
    public float HitpointRatio => Definition.Health <= 0 ? 1f : (float)Hitpoints / Definition.Health;

    /// <summary>
    /// <c>Military+0x90</c> <c>destroyCountdown</c>: −1 when not running (S 0055fef0).
    /// </summary>
    public int DestroyCountdown { get; internal set; } = -1;

    /// <summary>
    /// <c>Military+0x70</c>: the fight this building is the target of (set by <see cref="MilitarySystem"/>'s fights); none
    /// outside a fight. A valid one blocks the flag's removal (<c>Flag::GetRemoveBlockReason</c> S 00669f70, reason 3).
    /// </summary>
    public EntityId Fight { get; internal set; } = EntityId.None;

    /// <summary>
    /// +0xec <c>tickCounter</c>: the deposit and animal search counter, 0..100 (§3.9).
    /// </summary>
    public int TickCounter { get; internal set; }

    /// <summary>
    /// +0xf0 <c>resourceSearchCounter</c>: the mine resource search counter, 0..100.
    /// </summary>
    public int ResourceSearchCounter { get; internal set; }

    /// <summary>
    /// +0x90 <c>fieldConnection</c>: the linked map-resource cell of a mine; <see cref="MapPos.None"/> when none. A change marks
    /// the workers for the presentation (their work target, <see cref="VillageSystem.MarkWorkersRenderInputs"/>).
    /// </summary>
    public MapPos FieldConnection
    {
        get => fieldConnection;
        internal set
        {
            if (fieldConnection == value) return;
            fieldConnection = value;
            Village?.MarkWorkersRenderInputs(this);
        }
    }

    MapPos fieldConnection = MapPos.None;

    /// <summary>
    /// +0x50 <c>depositRef</c>: the linked deposit (modes 1 and 2). A change marks the workers as <see cref="FieldConnection"/>
    /// does.
    /// </summary>
    public EntityId Deposit
    {
        get => deposit;
        internal set
        {
            if (deposit == value) return;
            deposit = value;
            Village?.MarkWorkersRenderInputs(this);
        }
    }

    EntityId deposit = EntityId.None;

    /// <summary>
    /// +0x70 <c>animalRef</c>: the linked animal (mode 7). A change marks the workers as <see cref="FieldConnection"/> does.
    /// </summary>
    public EntityId Animal
    {
        get => animal;
        internal set
        {
            if (animal == value) return;
            animal = value;
            Village?.MarkWorkersRenderInputs(this);
        }
    }

    EntityId animal = EntityId.None;

    /// <summary>
    /// <c>Depot+0x74</c> <c>settlerRefs</c>: the carriers the building sent out with a ware (detached on teardown).
    /// </summary>
    public List<EntityId> DepotSettlers { get; } = new();

    /// <summary>
    /// +0xcc <c>orders</c>: the open settler orders linked to this building, in linking order.
    /// </summary>
    [ModApi]
    public List<SettlerOrder> Orders { get; } = new();

    /// <summary>
    /// +0x100 <c>destroyed</c>: torn down without effects (batch editing, an ownership change).
    /// </summary>
    public bool Destroyed { get; internal set; }

    /// <summary>
    /// The building is finished: its own construction has no work left (<c>IsUnderConstruction</c> S 00526ed0 false).
    /// </summary>
    [ModApi]
    public bool Finished => !Construction.IsUnderConstruction;

    /// <summary>
    /// Whether an order of the building wants the good (<c>OrderContainer::HasOrderForGood</c>).
    /// </summary>
    public bool HasOrderFor(RegistryEntry good)
    {
        foreach (var o in Orders)
            if (ReferenceEquals(o.Good, good)) return true;
        return false;
    }
}

/// <summary>
/// The constants of <c>NVillage::Workers</c> (S 0055b5b0).
/// </summary>
public static class Workers
{
    /// <summary>
    /// The worker slots of a building (ten references of 0x20 bytes at +0x10).
    /// </summary>
    public static int SlotCount => 10;
}
