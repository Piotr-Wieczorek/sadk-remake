using Sadk.Engine;

namespace Core.Game.Rendering.FogOfWar;

/// <summary>
/// What the viewing player is shown as explored (docs/remake/renderer.md §4.5): the one source the match's presentation asks
/// of a cell. The fog of war builds its textures and answers its tests from it (<see cref="FogOfWarLayer"/>, so the shaders
/// and every layer that hides by the fog follow it), the minimap paints its mask and overlays by it, the world's hover tip
/// and the scene's effects test it. core.game's source is <see cref="ViewerExploration"/>, the viewing player's own
/// exploration (the original's <c>NMap::Exploration::IsExplored</c> for the local player); a mod replaces or wraps it as a
/// service of the map (<see cref="MapServices"/>):
/// <code><![CDATA[
/// ctx.Register(MapServices.Registry, "mymod.sharedVision",
///     MapServices.Of<IExplorationSource>((renderer, own) => new SharedVision(own, renderer)));
/// ]]></code>
/// Whether the fog is drawn at all (the setting, a cinematic) stays the fog of war's (<see cref="IFogOfWar.Active"/>), and a
/// rule of the original that tests another player's exploration (the building pick's owner, <see cref="Selection.WorldPicks"/>)
/// reads the world, not this source.
/// </summary>
[ModApi(Since = "0.4")]
public interface IExplorationSource
{
    /// <summary>
    /// Whether the viewing player is shown the cell as explored.
    /// </summary>
    bool IsExplored(int x, int y);

    /// <summary>
    /// Whether an exploration change of <paramref name="player"/> can change what this source answers. The shown map then
    /// takes that player's explored cells over the change's rectangle (<see cref="ViewerExploration.Explored"/> reads them),
    /// and the parts that follow the viewing player's exploration (the fog, the buildings' fog flags, the streets, the
    /// minimap) hear of it as a change of the viewer's. core.game's source follows the viewing player alone.
    /// </summary>
    bool Follows(int player);
}

/// <summary>
/// core.game's exploration source (<see cref="IExplorationSource"/>): the viewing player's explored cells as the shown map
/// holds them (<see cref="MapData.ViewingPlayer"/>; <see cref="MapChangeRelay"/> copies them from the world's grids with every
/// change), everything explored without a viewing player (the map view). The fog of war's layer offers it.
/// </summary>
/// <param name="shown">the shown map, read at every call (null: nothing shown yet)</param>
[ModApi(Since = "0.4")]
public sealed class ViewerExploration(Func<MapData?> shown) : IExplorationSource
{
    /// <inheritdoc/>
    public bool IsExplored(int x, int y) => shown() is not { } map || map.ViewingPlayer < 0 || Explored(map, map.ViewingPlayer, x, y);

    /// <inheritdoc/>
    public bool Follows(int player) => shown() is { } map && player == map.ViewingPlayer;

    /// <summary>
    /// Whether <paramref name="player"/> has explored a cell as the shown map holds it: false outside the map, for a player
    /// the map has no plane for, and while the shown map holds none of the player's cells (it holds the viewing player's and
    /// those of the players a source follows, <see cref="IExplorationSource.Follows"/>).
    /// </summary>
    public static bool Explored(MapData shown, int player, int x, int y)
    {
        var m = shown.Map;
        if (player < 0 || player >= m.Exploration.Length || (uint)x >= (uint)m.Width || (uint)y >= (uint)m.Height) return false;
        var plane = m.Exploration[player];
        int i = y * m.Width + x;
        return i < plane.Length && plane[i] != 0;
    }
}
