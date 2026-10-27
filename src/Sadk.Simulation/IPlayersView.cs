namespace Core.Game;

/// <summary>
/// What the presentation reads of the player table.
/// </summary>
public interface IPlayersView
{
    bool IsActive(int index);
    IMilitarySettingsView MilitaryOf(int index);
    IPlayerView PlayerOf(int index);
}
