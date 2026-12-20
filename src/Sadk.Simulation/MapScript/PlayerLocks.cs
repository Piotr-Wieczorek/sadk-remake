using Core.Game.Sacrifices;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The player entries' lock maps that the sacrifice system does not keep (players-victory.md §3.10): <c>lockMaps[c]</c>, a
/// <c>std::map&lt;int id, u8&gt;</c> per category at <c>Player + 0x64 + 12·c</c>. Category 0 holds building types
/// (<c>menu.lockBuilding</c> / <c>unlockBuilding</c>), category 3 job types (<c>menu.lockJob</c> / <c>unlockJob</c>); categories 1 and 2
/// are the sacrifice system's (<see cref="SacrificeSystem.LockSacrifice"/>, <see cref="SacrificeSystem.AddSacrificeOffer"/>). Map
/// scripts are the base game's writers, a mod may write them too. The maps are the player table's (<see cref="PlayerTable.Locks"/>)
/// and are saved with the player's remake state and in the state hash, not in the original's checksum: the original's
/// <c>Player::Store</c> (S 005be240) writes none of them, so its locks are gone after a load until a script sets them again in
/// <c>onLoaded</c>, as the shipped scripts do; a lock set elsewhere (a mod's, a script's in <c>onStarted</c>) was lost, and is
/// kept here. Every lock or unlock that changes a map is announced as <see cref="PlayerLockChanged"/>, made while wanted; a
/// loaded lock is not.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class PlayerLocks
{
    /// <summary>
    /// The category of building types (read by <c>Village_CheckBuildingPlacement</c> S 005576e0 and the build menu S 00634db0).
    /// </summary>
    public const int Buildings = 0;

    /// <summary>
    /// The category of job types, queried with soldier types (read by <c>SoldierUpgrade::FindUpgradableSoldier</c> S 005698a0
    /// and <c>VillageSoldierTrainingSlot_CanStart</c> S 00569cb0, through <see cref="JobLocks"/>; the casern info box S 0063b590
    /// asks it too and discards the answer).
    /// </summary>
    public const int Jobs = 3;

    readonly SortedDictionary<int, byte>[,] maps = new SortedDictionary<int, byte>[PlayerTable.SlotCount, 4];
    readonly SimSystem? owner;

    /// <summary>
    /// Lock maps that announce nothing (no world).
    /// </summary>
    public PlayerLocks() { }

    /// <summary>
    /// The lock maps of <paramref name="owner"/>'s world: its changes are announced in it.
    /// </summary>
    internal PlayerLocks(SimSystem owner) => this.owner = owner;

    SortedDictionary<int, byte> Map(int player, int category) => maps[player, category] ??= new SortedDictionary<int, byte>();

    /// <summary>
    /// <c>Player::IsLocked(c, id)</c> S 005be970: the stored byte, 0 when absent; false for a player index that is no slot.
    /// </summary>
    public bool IsLocked(int player, int category, int id) =>
        PlayerTable.IsSlot(player) && (uint)category < 4 && maps[player, category] is { } m && m.TryGetValue(id, out byte b) && b != 0;

    /// <summary>
    /// <c>Player::SetLockFlag(c, id)</c> S 005bfeb0: the byte set to 1; announced when it was not locked.
    /// </summary>
    public void Lock(int player, int category, int id)
    {
        bool was = IsLocked(player, category, id);
        Map(player, category)[id] = 1;
        if (!was) Changed(player, category, id, true);
    }

    /// <summary>
    /// <c>Player::Unlock(c, id)</c> S 005bf040: the entry erased; announced when it was locked.
    /// </summary>
    public void Unlock(int player, int category, int id)
    {
        bool was = IsLocked(player, category, id);
        maps[player, category]?.Remove(id);
        if (was) Changed(player, category, id, false);
    }

    /// <summary>
    /// A lock a loaded world gets back (the map script's own, <see cref="MapScript.ForbidBuilding"/>): the byte set as
    /// <see cref="Lock"/> does, not announced, since the match that was saved had it already.
    /// </summary>
    internal void Restore(int player, int category, int id) => Map(player, category)[id] = 1;

    /// <summary>
    /// <c>ai::player::Player::ClearLockMaps</c> S 005be9e0 (from <c>Player::Reset</c>): every map of the player emptied; each lock
    /// it held announced as lifted, by category and id.
    /// </summary>
    public void Clear(int player)
    {
        for (int c = 0; c < 4; c++)
        {
            if (maps[player, c] is not { Count: > 0 } m) continue;
            int[]? lifted = Wanted ? m.Where(kv => kv.Value != 0).Select(kv => kv.Key).ToArray() : null;
            m.Clear();
            if (lifted is not null) foreach (int id in lifted) Changed(player, c, id, false);
        }
    }

    bool Wanted => owner?.World is { } w && w.Wants<PlayerLockChanged>();

    void Changed(int player, int category, int id, bool locked)
    {
        if (Wanted) owner!.World.Emit(new PlayerLockChanged(player, category, id, locked));
    }

    /// <summary>
    /// Whether the player has a lock in any map (what the player's tail and state hash write only then).
    /// </summary>
    internal bool Holds(int player)
    {
        for (int c = 0; c < 4; c++)
            if (maps[player, c] is { } m)
                foreach (var b in m.Values)
                    if (b != 0) return true;
        return false;
    }

    /// <summary>
    /// The player's locks in the player's tail (<see cref="Player.Save"/>): the count of maps that hold one, per map in
    /// category order the category, the count and the locked ids in ascending order.
    /// </summary>
    internal void Save(int player, SaveWriter w)
    {
        int held = 0;
        for (int c = 0; c < 4; c++)
            if (LockedCount(player, c) > 0) held++;
        w.Count(held);
        for (int c = 0; c < 4; c++)
        {
            int n = LockedCount(player, c);
            if (n == 0) continue;
            w.Int32(c);
            w.Count(n);
            foreach (var (id, b) in maps[player, c]!)
                if (b != 0) w.Int32(id);
        }
    }

    /// <summary>
    /// <see cref="Save"/>'s locks read back, set as <see cref="Restore"/> sets them (not announced).
    /// </summary>
    internal void Load(int player, SaveReader r)
    {
        for (int k = r.Count(8); k > 0; k--)
        {
            int c = r.Int32();
            if ((uint)c >= 4) throw r.Fail($"player {player}: a lock map {c}");
            for (int n = r.Count(4); n > 0; n--) Restore(player, c, r.Int32());
        }
    }

    /// <summary>
    /// The player's locks for the state hash, in <see cref="Save"/>'s form.
    /// </summary>
    internal void WriteState(int player, ChecksumWriter w)
    {
        for (int c = 0; c < 4; c++)
        {
            int n = LockedCount(player, c);
            if (n == 0) continue;
            w.Int32(c);
            w.Int32(n);
            foreach (var (id, b) in maps[player, c]!)
                if (b != 0) w.Int32(id);
        }
    }

    /// <summary>
    /// Every map emptied without an announcement, for a load into the table.
    /// </summary>
    internal void ResetForLoad()
    {
        foreach (var m in maps) m?.Clear();
    }

    int LockedCount(int player, int category)
    {
        if (maps[player, category] is not { } m) return 0;
        int n = 0;
        foreach (var b in m.Values)
            if (b != 0) n++;
        return n;
    }

    /// <summary>
    /// The ids of a map in ascending order, for the presentation (the build menu).
    /// </summary>
    public IReadOnlyCollection<int> Locked(int player, int category) =>
        PlayerTable.IsSlot(player) && (uint)category < 4 && maps[player, category] is { } m
            ? m.Where(kv => kv.Value != 0).Select(kv => kv.Key).ToArray()
            : Array.Empty<int>();
}

/// <summary>
/// A building owner's job locks as the soldier training asks them (<c>Player::IsLocked(owner, 3, soldier good)</c> S 005be970,
/// the owner being the building's player, <c>building +8</c>): <see cref="PlayerLocks.Jobs"/> of <paramref name="Locks"/> for
/// <paramref name="Player"/>. Without lock maps (a world without map scripts) nothing is locked.
/// </summary>
public readonly record struct JobLocks(PlayerLocks? Locks, int Player)
{
    /// <summary>
    /// Whether the soldier good is locked for the player.
    /// </summary>
    public bool IsLocked(Sadk.Engine.Registry.RegistryEntry good) => Locks?.IsLocked(Player, PlayerLocks.Jobs, good.Id) == true;
}

/// <summary>
/// A player's lock changed (docs/remake/mod-api.md M5, api-27; mod-surface.md A10): a building type or a job type (soldier good)
/// locked (<c>Player::SetLockFlag</c> S 005bfeb0) or unlocked (<c>Player::Unlock</c> S 005bf040, <c>ClearLockMaps</c> S 005be9e0) in
/// the player's lock maps (<see cref="PlayerLocks"/>), by a map script's <c>menu.lock*</c> / <c>menu.unlock*</c> or a mod. A lock
/// set again or a lock lifted that was not set changes nothing and is not announced; a loaded world's restored locks neither.
/// Made while wanted (<see cref="World.Wants{T}"/>).
/// </summary>
/// <param name="Player">the player</param>
/// <param name="Category">the lock map: <see cref="PlayerLocks.Buildings"/> or <see cref="PlayerLocks.Jobs"/> (1 and 2 are the
/// sacrifice system's, which keeps them itself)</param>
/// <param name="Id">the building type's or the good's registry id</param>
/// <param name="Locked">locked now; false: lifted</param>
[ModApi(Since = "0.4")]
public sealed record PlayerLockChanged(int Player, int Category, int Id, bool Locked) : SimEvent;
