namespace Sadk.Engine.Intents;

/// <summary>
/// The map a mode enters (<see cref="IMapMode"/>).
/// </summary>
/// <param name="Map">the package's logical path or name</param>
/// <param name="RunsScript">the mode runs the map's script (a match), so the player is asked about its C# scripts first</param>
/// <param name="CodeRequired">the map is not entered without its code (a match with other players, who all run it): the question
/// offers no "without", and an earlier one does not count</param>
[ModApi(Since = "0.3")]
public sealed record MapUse(string Map, bool RunsScript, bool CodeRequired = false)
{
    /// <summary>
    /// The mods of the room's host when the map is a network room's (docs/remake/mods.md §9.2): they come in place of the player's own
    /// mods of the match set; null for the player's own set.
    /// </summary>
    public Sadk.Engine.Mods.RoomMods? Room { get; init; }
}

/// <summary>
/// A mode that shows or plays a map package says which one before it is entered, so the engine loads the mods the map brings and
/// asks the player before its code runs (docs/remake/map-editor.md §6.1, §6.3). A mode without it has the player's own mods: the
/// map's leave when it is entered.
/// <para>
/// An overlay may implement it too (the rooms of the lobby and the LAN, §6.3): it waits for its map's mods as a mode does. When the
/// set is switched for it, the game starts again with its first mode under it, and that mode keeps the overlay's map. Opened without a
/// map it gives the player's own set back.
/// </para>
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
    /// The map the mode or overlay would enter with these parameters, null for none. Asked on a new object of it before anything
    /// that runs is left, so it only reads.
    /// </summary>
    MapUse? MapOf(Intent args);
}
