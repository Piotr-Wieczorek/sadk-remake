namespace Sadk.Engine.Intents;

/// <summary>
/// The map a mode enters (<see cref="IMapMode"/>).
/// </summary>
/// <param name="Map">the package's logical path or name</param>
/// <param name="RunsScript">the mode runs the map's script (a match), so the player is asked about its C# scripts first</param>
[ModApi(Since = "0.3")]
public sealed record MapUse(string Map, bool RunsScript);

/// <summary>
/// A mode that shows or plays a map package says which one before it is entered, so the engine loads the mods the map brings and
/// asks the player before its code runs (docs/remake/map-editor.md §6.1, §6.3). A mode without it has the player's own mods: the
/// map's leave when it is entered.
/// <code><![CDATA[
/// [Mode("mymod.tour")]
/// public sealed class TourMode : Mode<TourParams>, IMapMode
/// {
///     public MapUse? MapOf(Intent args) => args.String("map") is { } map ? new MapUse(map, RunsScript: false) : null;
///     ...
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public interface IMapMode
{
    /// <summary>
    /// The map the mode would enter with these parameters, null for none. Asked on a new object of the mode before the mode that
    /// runs is left, so it only reads.
    /// </summary>
    MapUse? MapOf(Intent args);
}
