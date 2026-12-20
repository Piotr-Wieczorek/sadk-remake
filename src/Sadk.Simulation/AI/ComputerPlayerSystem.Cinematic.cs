using Core.Game.MapScript;

namespace Core.Game.AI;

public sealed partial class ComputerPlayerSystem : ICinematicPause
{
    /// <summary>
    /// <c>nGame::System::BeginCinematic</c> S 00782b60's first step: the computer players' enabled byte kept
    /// (<see cref="EnabledBeforeCinematic"/>, <c>nGame::System +0x634</c>) and cleared.
    /// </summary>
    public void BeginCinematic()
    {
        EnabledBeforeCinematic = Enabled;
        Enabled = false;
    }

    /// <summary>
    /// <c>nGame::System::EndCinematic</c> S 00782bb0's first step: the kept byte restored.
    /// </summary>
    public void EndCinematic() => Enabled = EnabledBeforeCinematic;
}
