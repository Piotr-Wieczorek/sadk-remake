using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// The tabs of Edit, Environment (docs/remake/map-editor.md §3.3; <see cref="EnvironmentTab"/>), in their order under the list of
/// the map, its zones and its hours. core.mapeditor's are Light, Water and sky, Weather and Day (<see cref="EnvironmentDialog"/>);
/// a mod adds a tab of its own the same way:
/// <code><![CDATA[
/// ctx.Register(EnvironmentTabs.Registry, new EnvironmentTab("mymod.fireflies", "!mymod.environment.fireflies", 900, t => MyTab.Build(t))
///     { Fill = t => MyTab.Fill(t) });
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class EnvironmentTabs
{
    /// <summary>
    /// The tabs by id, in their order.
    /// </summary>
    public static readonly RegistryKey<EnvironmentTab> Registry = EditorEntries.Key<EnvironmentTab>("core.mapeditor.environmentTabs");

    /// <summary>
    /// The ids of core.mapeditor's tabs.
    /// </summary>
    public const string LightId = "light", WaterId = "water", WeatherId = "weather", DayId = "day";

    /// <summary>
    /// core.mapeditor's tabs: the light and the values of the map, a zone or an hour; and the remake's additions, the water's and the
    /// sky's values, the weather and its spells, the day's hours (filled by the dialog itself).
    /// </summary>
    public static IReadOnlyList<EnvironmentTab> Own { get; } =
    [
        new(LightId, "!core.mapeditor.environment.tab.light", 100, t => t.Dialog.LightTab()),
        new(WaterId, "!core.mapeditor.environment.tab.water", 200, t => t.Dialog.WaterAndSkyTab()),
        new(WeatherId, "!core.mapeditor.environment.tab.weather", 300, t => t.Dialog.WeatherTab()),
        new(DayId, "!core.mapeditor.environment.tab.day", 400, t => t.Dialog.DayTab()),
    ];
}

/// <summary>
/// A tab of Edit, Environment (<see cref="EnvironmentTabs.Registry"/>): its id, its title (a text key), its order, what builds its
/// page when the dialog opens, and what fills its rows each time the environment, the choice in the list or the map's format
/// changes (after the dialog filled its own).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record EnvironmentTab(string Id, string Text, int Order, Func<EnvironmentTabParts, Control> Build) : IEditorEntry
{
    /// <summary>
    /// Fills the tab's rows from the state, or null for a tab whose rows fill themselves.
    /// </summary>
    public Action<EnvironmentTabParts>? Fill { get; init; }
}

/// <summary>
/// What a tab is built and filled with: the open dialog, the environment's view of the editor (the state, its history steps by
/// <see cref="EnvironmentState.Change"/>, the chosen zone or hour), and whether the map's format holds the remake's additions.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record EnvironmentTabParts(EnvironmentDialog Dialog, EnvironmentView View)
{
    /// <summary>The open editor.</summary>
    public EditorContext Context => View.Context;

    /// <summary>The map's environment and its zones, every change a step of the history.</summary>
    public EnvironmentState State => View.State;

    /// <summary>The zone chosen in the list, or -1 for the map (or an hour).</summary>
    public int Zone => View.Selected;

    /// <summary>The hour of the day chosen in the list, or -1.</summary>
    public int Hour => View.SelectedHour;

    /// <summary>
    /// Whether the map's format holds none of the remake's environment additions (<see cref="MapFormat.EnvironmentAdditions"/>):
    /// what a tab adds is then greyed "Remake format only".
    /// </summary>
    public bool Original => !Context.Session.Format.EnvironmentAdditions;
}
