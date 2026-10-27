namespace Core.Game;

/// <summary>
/// The values of <c>Player+0xec</c> <c>state</c>, the start resources of the match (<c>GameLoadDescriptor+0x20</c>, the setup's
/// <c>StartResources</c> combo box, players-victory.md §2.4; the names are the UI keys' <c>..._STARTRESOURCES_*</c>): kept as the
/// original's numbers because saves store them and the checksum compares them.
/// </summary>
public static class StartResourceLevels
{
    public const int High = 0, Medium = 1, Low = 2, Hardcore = 3;
}
