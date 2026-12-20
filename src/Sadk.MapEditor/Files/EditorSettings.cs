using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// The editor's settings (docs/remake/map-editor.md §2, §3; <see cref="SettingScope.User"/>, kept in the mod profile and listed in no
/// section of the options), declared by their attributes on this class: the maps opened last (File), the status bar's fields in
/// the user's order (§2), the last file and size of Render map (§3.1), where the icon bar stands (§2, View), whether trees and
/// stones go on any land (§4.2), the editor's look and the tools' choices (this class's other parts).
/// </summary>
[ModApi(Since = "0.3")]
[UserSetting(Recent, Default = "", Unlisted = true, Order = 1, Description = "The maps opened last")]
[UserSetting(StatusFields, Default = "", Unlisted = true, Order = 2, Description = "The status bar's fields")]
[UserSetting(RenderFile, Default = "", Unlisted = true, Order = 3, Description = "Render map: the picture's file")]
[UserSetting(RenderWidth, Default = 2048, Unlisted = true, Order = 4, Description = "Render map: width")]
[UserSetting(RenderHeight, Default = 2048, Unlisted = true, Order = 5, Description = "Render map: height")]
[UserSetting(Toolbar, Default = ToolbarHorizontal, Unlisted = true, Order = 6, Description = "Where the icon bar stands")]
[UserSetting(DepositsOnAnyLand, Default = true, Unlisted = true, Order = 7, Description = "Trees and stones on any land")]
public sealed partial class EditorSettings
{
    /// <summary>
    /// The maps opened or saved last, newest first, their logical paths separated by <c>|</c> (File: the four maps opened last).
    /// </summary>
    public const string Recent = "core.mapeditor.recent";

    /// <summary>
    /// The status bar's fields the user chose, in their order, their ids separated by commas; empty: the fields shown at first.
    /// </summary>
    public const string StatusFields = "core.mapeditor.statusfields";

    /// <summary>
    /// Render map's output file (§3.1: remembered between runs).
    /// </summary>
    public const string RenderFile = "core.mapeditor.render.file";

    /// <summary>
    /// Render map's width in pixels.
    /// </summary>
    public const string RenderWidth = "core.mapeditor.render.width";

    /// <summary>
    /// Render map's height in pixels.
    /// </summary>
    public const string RenderHeight = "core.mapeditor.render.height";

    /// <summary>
    /// Where the icon bar stands (View, Toolbar; the maintainer's tester, 2026-12-11): <see cref="ToolbarHorizontal"/> (where
    /// <c>mapeditor/screen.xml</c> docks it, at first under the menu bar), <see cref="ToolbarOff"/>, <see cref="ToolbarBefore"/>
    /// (upright, in front of the object list) or <see cref="ToolbarAfter"/> (upright, behind it, beside the map view).
    /// </summary>
    public const string Toolbar = "core.mapeditor.toolbar";

    /// <summary>
    /// Trees and stones on any land, the mountains and the coast too (<see cref="Core.Game.Editing.MapEditing.DepositsOnAnyLand"/>; the
    /// maintainer's tester, 2026-12-12); off: the original editor's rule. On at first.
    /// </summary>
    public const string DepositsOnAnyLand = "core.mapeditor.deposits.anyland";

    /// <summary>The icon bar's places (<see cref="Toolbar"/>).</summary>
    public const string ToolbarHorizontal = "horizontal", ToolbarOff = "off", ToolbarBefore = "before", ToolbarAfter = "after";

    /// <summary>
    /// How many maps File lists as opened last (map-editor.md §3: four).
    /// </summary>
    public static int RecentCount { get; set; } = 4;

    /// <summary>
    /// Declares the editor's settings into <paramref name="s"/> as the mod set does from core.mapeditor's code (owner
    /// <c>core.mapeditor</c>): for a tool or a test that has no mod set.
    /// </summary>
    public static void DeclareAll(ModSettings s) => s.DeclareMod("core.mapeditor", new[] { typeof(EditorSettings) });

    /// <summary>
    /// The maps opened last, newest first.
    /// </summary>
    public static IReadOnlyList<string> RecentMaps(ModSettings s) =>
        s.Has(Recent) ? s.Get<string>(Recent).Split('|', StringSplitOptions.RemoveEmptyEntries).Take(RecentCount).ToList() : [];

    /// <summary>
    /// Puts a map first in the list of maps opened last.
    /// </summary>
    public static void Remember(ModSettings s, string path)
    {
        if (!s.Has(Recent)) return;
        var list = RecentMaps(s).Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase)).Prepend(path).Take(RecentCount);
        s.Set(Recent, string.Join("|", list));
    }

    /// <summary>
    /// A string setting, or <paramref name="fallback"/> when the mod set does not declare it.
    /// </summary>
    public static string Text(ModSettings s, string name, string fallback = "") => s.Has(name) ? s.Get<string>(name) : fallback;

    /// <summary>
    /// A whole-number setting, or <paramref name="fallback"/> when the mod set does not declare it.
    /// </summary>
    public static int Number(ModSettings s, string name, int fallback) => s.Has(name) ? s.Get<int>(name) : fallback;

    /// <summary>
    /// A yes-or-no setting, or <paramref name="fallback"/> when the mod set does not declare it.
    /// </summary>
    public static bool Flag(ModSettings? s, string name, bool fallback) => s is not null && s.Has(name) ? s.Get<bool>(name) : fallback;

    /// <summary>
    /// Sets a setting the mod set declares (nothing otherwise).
    /// </summary>
    public static void Put(ModSettings s, string name, object value)
    {
        if (s.Has(name)) s.Set(name, value);
    }
}
