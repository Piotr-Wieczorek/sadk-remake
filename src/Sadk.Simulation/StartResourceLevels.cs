namespace Core.Game;

/// <summary>
/// The values of <c>Player+0xec</c> <c>state</c>, the start resources of the match (<c>GameLoadDescriptor+0x20</c>, the setup's
/// <c>StartResources</c> combo box, players-victory.md §2.4; the names are the UI keys' <c>..._STARTRESOURCES_*</c>): kept as the
/// original's numbers because saves store them and the checksum compares them.
/// <para>
/// <see cref="Hardcore"/> is the campaign's fourth difficulty, the diamond (<c>DiffButton3</c>, <c>!tooltip_severity_hardcore</c>):
/// a computer gets its tribe's bonus stock and its mines need no food (<see cref="Player.GetsStartBonus"/>,
/// <see cref="Player.MinesNeedFood"/>). The original offers it only in the campaign once its last map is won; the remake offers
/// it from the start, in the campaign and in the free game (core.mainmenu's <c>patches/campaign.xml</c>, core.game's
/// <c>patches/free-game.xml</c>).
/// </para>
/// </summary>
public static class StartResourceLevels
{
    public const int High = 0, Medium = 1, Low = 2, Hardcore = 3;
}
