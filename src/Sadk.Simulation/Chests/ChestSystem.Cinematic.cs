using Core.Game.MapScript;

namespace Core.Game.Chests;

public sealed partial class ChestSystem : ICinematicPause
{
    /// <summary>
    /// <c>nGame::System::BeginCinematic</c> S 00782b60: the chests' enabled byte cleared (<c>LogicChestSystem +0x24</c>).
    /// </summary>
    public void BeginCinematic() => Enabled = false;

    /// <summary>
    /// <c>nGame::System::EndCinematic</c> S 00782bb0: the chests enabled again (<c>LogicChestSystem::Enable</c> S 0052d090).
    /// </summary>
    public void EndCinematic() => Enabled = true;
}
