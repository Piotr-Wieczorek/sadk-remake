using Sadk.Engine.Mods;

namespace Core.MapEditor;

// The settings of the editor's look (docs/remake/map-editor.md §2, the look): the game's look or Godot's plain controls (View, Look),
// and the object list's width (§4.2, dragged at its edge).
[UserSetting(Look, Default = LookGame, Choices = new[] { LookGame, LookPlain }, Unlisted = true, Order = 8, Description = "The editor's look")]
[UserSetting(LeftPanelWidth, Default = 0, Unlisted = true, Order = 9, Description = "The object list's width")]
public sealed partial class EditorSettings
{
    /// <summary>
    /// The editor's look (View, Look; <see cref="EditorLook"/>): <see cref="LookGame"/>, the game's frames, buttons, fonts and colours
    /// from the converted installation's interface pictures (at first), or <see cref="LookPlain"/>, Godot's own controls as the
    /// engine's theme draws them.
    /// </summary>
    public const string Look = "core.mapeditor.look";

    /// <summary>The editor's looks (<see cref="Look"/>).</summary>
    public const string LookGame = "game", LookPlain = "plain";

    /// <summary>
    /// The left panel's width in pixels as the user dragged it at its edge (the maintainer's tester, 2026-12-13: the object list's names
    /// were cut); 0 at first: the width <c>mapeditor/screen.xml</c> gives the region.
    /// </summary>
    public const string LeftPanelWidth = "core.mapeditor.leftpanel.width";
}
