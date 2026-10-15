using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// A player's military settings (<c>NPlayer::Military</c>, game-commands.md §2.5): the garrison allocation factors per
/// distance tier, the "ignore distance" flags per other player and the share of soldiers that defend. The in-game settings
/// panel sets them with commands; the allocation and the defence are the military subsystem's (military.md §3.1).
/// </summary>
public sealed class MilitarySettings : IMilitarySettingsView
{
    readonly bool[] ignoreDistance = new bool[PlayerTable.SlotCount];

    public MilitarySettings() => Reset();

    /// <summary>
    /// Allocation factor, far tier (+0x08).
    /// </summary>
    public float FarFactor { get; set; }

    /// <summary>
    /// Allocation factor, medium tier (+0x0c).
    /// </summary>
    public float MediumFactor { get; set; }

    /// <summary>
    /// Allocation factor, near tier (+0x10).
    /// </summary>
    public float NearFactor { get; set; }

    /// <summary>
    /// The share of soldiers that defend (+0x1c).
    /// </summary>
    public float DefenseFactor { get; set; }

    /// <summary>
    /// Whether this player's buildings ignore the distance to player <c>other</c> (+0x14 + other).
    /// </summary>
    public bool IgnoresDistanceTo(int other) => ignoreDistance[other];

    public void SetIgnoreDistance(int other, bool value) => ignoreDistance[other] = value;

    /// <summary>
    /// The defaults, constants of the code and not data (<c>NPlayer::Military::ResetDefaults</c> S 005c0930;
    /// game-commands.md §2.5): far 0.1, medium 0.3, near 1.0, defence 0.5, no flag set.
    /// </summary>
    public void Reset()
    {
        FarFactor = 0.1f;
        MediumFactor = 0.3f;
        NearFactor = 1.0f;
        DefenseFactor = 0.5f;
        Array.Clear(ignoreDistance);
    }

    /// <summary>
    /// The original's order (<c>NPlayer::Military::Store</c> S 005c09d0): three floats, eight flag bytes, one float.
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Single(FarFactor);
        w.Single(MediumFactor);
        w.Single(NearFactor);
        foreach (var f in ignoreDistance) w.Bool(f);
        w.Single(DefenseFactor);
    }
}

/// <summary>
/// What the presentation reads of a player's military settings.
/// </summary>
public interface IMilitarySettingsView
{
    float FarFactor { get; }
    float MediumFactor { get; }
    float NearFactor { get; }
    float DefenseFactor { get; }
    bool IgnoresDistanceTo(int other);
}

/// <summary>
/// What the presentation reads of the player table.
/// </summary>
public interface IPlayersView
{
    bool IsActive(int index);
    IMilitarySettingsView MilitaryOf(int index);
}

/// <summary>
/// One slot of the player table.
/// </summary>
public sealed class Player
{
    internal Player(int index) => Index = index;

    public int Index { get; }
    public bool Active { get; internal set; }
    public MilitarySettings Military { get; } = new();
}

/// <summary>
/// The player table (<c>ai::player::PlayerTable</c>, eight slots of 0xf0 bytes, logic-core.md §2.1) as step 4 of the tick
/// (<c>PlayerTable::UpdateAll</c> S 005bddd0: each active player's update, slot 0..7). For now it holds which slots take
/// part and their military settings; the stocks, the tribe, the team, exploration and victory state come with the
/// world build.
/// </summary>
[SimSystem("core.game.players", After = "core.game.streetplanners")]
public sealed class PlayerTable : SimSystem, IPlayersView
{
    /// <summary>
    /// The simulation's player slots (<c>NLogic::System::ctor</c> S 00528360: street planners, player table and victory
    /// conditions are eight each).
    /// </summary>
    public static int SlotCount => 8;

    readonly Player[] players = Enumerable.Range(0, SlotCount).Select(i => new Player(i)).ToArray();

    public Player this[int index] => players[index];

    /// <summary>
    /// Whether <c>index</c> names a slot at all (the original does not check a sender's index, game-commands.md §2.2).
    /// </summary>
    public static bool IsSlot(int index) => index >= 0 && index < SlotCount;

    public bool IsActive(int index) => IsSlot(index) && players[index].Active;

    public IMilitarySettingsView MilitaryOf(int index) => players[index].Military;

    public override void Start(MatchSetup setup)
    {
        foreach (var p in setup.Players)
        {
            if (!IsSlot(p)) throw new InvalidDataException($"the setup names player {p}; the table has slots 0..{SlotCount - 1}");
            players[p].Active = true;
        }
    }

    /// <summary>
    /// The original's frame (<c>PlayerTable::StoreChecksum</c> S 005bde70): per slot -1 when inactive, else the index and
    /// the player's state; of that state only the military settings exist yet (<c>Player::StoreChecksum</c> S 005be6e0).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        foreach (var p in players)
        {
            if (!p.Active) { w.Int32(-1); continue; }
            w.Int32(p.Index);
            p.Military.WriteChecksum(w);
        }
    }
}
