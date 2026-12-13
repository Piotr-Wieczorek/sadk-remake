using Core.Game.Rendering.Hud;
using Godot;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace Core.MapEditor;

/// <summary>
/// The in-match minimap's frame for the editor's minimap in the game's look (docs/remake/map-editor.md §2, the look): the round brass
/// border of <c>menuingame.xml</c> <c>miniMapBorder</c> drawn over the region, the minimap's picture in the border's opening, where
/// <c>miniMap</c> stands under it (the border is <c>miniMap</c>'s child in the match, <c>Game::SetupHud</c> S 005ed700, placed by its
/// deployment), and masked as the match masks it (<c>miniMap</c>'s shape: <c>ui_mask_minimap</c>, <see cref="HudFrame.MaskShaderMaterial"/>).
/// Read from the layouts, so a mod's change to them is the editor's too.
/// </summary>
/// <param name="Border">the border's picture</param>
/// <param name="Inner">where the minimap's picture stands in the border, in fractions of the border's size</param>
/// <param name="Shape">the minimap's shape (its mask)</param>
public sealed record MinimapFrame(Texture2D Border, Rect2 Inner, UiElement Shape)
{
    /// <summary>
    /// The frame of the layouts, or null when they have no minimap, no border or its picture is missing (the editor's minimap is then
    /// drawn square, as in the plain look).
    /// </summary>
    public static MinimapFrame? Read(RenderContext rc)
    {
        var templates = new UiTemplates(rc.Document(UiLayout.TemplatesFile));
        if (rc.Document(UiLayout.IngameFile)?.Root is not { } root || root.Element(MinimapWidget.ElementName) is not { } miniXml
            || root.Element(MinimapBorderWidget.ElementName) is not { } borderXml) return null;
        var mini = templates.Element(miniXml);
        var border = templates.Element(borderXml);
        var shape = border.Child("shape");
        if (mini.DeploymentPair("size") is not { X: > 0, Y: > 0 } size
            || UiLayout.Region(shape.Attr("texture"), shape.Attr("mapping")) is not { } picture || rc.Texture(picture.Texture) is not { } atlas) return null;
        var place = border.Rect(size, HudFrame.Reference);
        if (place.Size.X <= 0 || place.Size.Y <= 0) return null;
        return new MinimapFrame(UiBuilder.Atlas(atlas, picture.Region), new Rect2(-place.Position / place.Size, size / place.Size), mini.Child("shape"));
    }
}
