using Core.Game.Sacrifices;

namespace Core.Game.MapScript;

/// <summary>
/// The player entries' lock maps that the sacrifice system does not keep (players-victory.md §3.10): <c>lockMaps[c]</c>, a
/// <c>std::map&lt;int id, u8&gt;</c> per category at <c>Player + 0x64 + 12·c</c>. Category 0 holds building types
/// (<c>menu.lockBuilding</c> / <c>unlockBuilding</c>), category 3 job types (<c>menu.lockJob</c> / <c>unlockJob</c>); categories 1 and 2
/// are the sacrifice system's (<see cref="SacrificeSystem.LockSacrifice"/>, <see cref="SacrificeSystem.AddSacrificeOffer"/>). Map
/// scripts are the only writers; the maps are neither saved nor in the checksum, and the shipped scripts set them again in
/// <c>onLoaded</c>.
/// </summary>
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

    SortedDictionary<int, byte> Map(int player, int category) => maps[player, category] ??= new SortedDictionary<int, byte>();

    /// <summary>
    /// <c>Player::IsLocked(c, id)</c> S 005be970: the stored byte, 0 when absent; false for a player index that is no slot.
    /// </summary>
    public bool IsLocked(int player, int category, int id) =>
        PlayerTable.IsSlot(player) && (uint)category < 4 && maps[player, category] is { } m && m.TryGetValue(id, out byte b) && b != 0;

    /// <summary>
    /// <c>Player::SetLockFlag(c, id)</c> S 005bfeb0: the byte set to 1.
    /// </summary>
    public void Lock(int player, int category, int id) => Map(player, category)[id] = 1;

    /// <summary>
    /// <c>Player::Unlock(c, id)</c> S 005bf040: the entry erased.
    /// </summary>
    public void Unlock(int player, int category, int id) => maps[player, category]?.Remove(id);

    /// <summary>
    /// <c>ai::player::Player::ClearLockMaps</c> S 005be9e0 (from <c>Player::Reset</c>): every map of the player emptied.
    /// </summary>
    public void Clear(int player)
    {
        for (int c = 0; c < 4; c++) maps[player, c]?.Clear();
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
