using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// What the presentation reads of a player.
/// </summary>
public interface IPlayerView
{
    int Index { get; }
    bool Active { get; }
    string Name { get; }

    /// <summary>
    /// The name is a text key (a computer's localised name).
    /// </summary>
    bool NameIsKey { get; }

    SlotKind Kind { get; }
    RegistryEntry? Tribe { get; }
    int ColorIndex { get; }
    int Team { get; }

    /// <summary>
    /// The start resources the player was created with (the original's <c>state</c>), one of <see cref="StartResourceLevels"/>.
    /// </summary>
    int State { get; }

    /// <summary>
    /// <c>Player::IsStateNotDefault</c> S 005be330: the player's mines need food.
    /// </summary>
    bool MinesNeedFood { get; }

    bool HasSpotted(int other);
    bool HasReached(int other);
    IMilitarySettingsView Military { get; }
}
