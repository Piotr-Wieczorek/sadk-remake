using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// What the presentation reads of the player table about the players' tribes and who has met whom (<c>ai::player::PlayerTable</c>,
/// <c>Player +0x44 tribeId</c>, the spotted flags): the match's music adds a tribe's tracks when the local player first sees one
/// of its players (<c>GameMusic_Update</c> S 0078c220).
/// </summary>
[ModApi]
[ReadModel.Asked]
public interface IPlayerContactsView
{
    /// <summary>
    /// The player slots (eight in the base game).
    /// </summary>
    int Slots { get; }

    /// <summary>
    /// The slot holds a player.
    /// </summary>
    bool IsActive(int slot);

    /// <summary>
    /// The tribe of the slot's player, null for none.
    /// </summary>
    RegistryEntry? TribeOf(int slot);

    /// <summary>
    /// The slot's player has spotted the other slot's (<c>Player::spotted[other]</c>).
    /// </summary>
    bool HasSpotted(int slot, int other);
}
