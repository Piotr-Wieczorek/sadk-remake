using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// <c>selectionPicBG</c> under the HUD root (<c>Game::SetupHud</c> S 005ed700): a picture through its shape's mask.
/// </summary>
public sealed class SelectionBackgroundWidget : IHudWidget
{
    public const string ElementName = "selectionPicBG";

    public void Build(HudWidgetContext hud)
    {
        var picBg = hud.Top("picture");
        HudFrame.Mask(hud.Frame.Render, picBg, hud.Element.Child("shape"));
    }
}

/// <summary>
/// <c>selectionPicture</c> under the HUD root (<c>Game::SetupHud</c> S 005ed700): the selected object drawn by
/// <see cref="SelectionPreview"/>, or <c>noSelectionTexture</c> of <c>&lt;selection&gt;</c>, both through the shape's mask. It
/// shows the render's picture while the render shows an object, else the layout's <c>noSelectionTexture</c>
/// (<c>UpdatePreviewImage</c> S 00615990; with no such texture the last picture stays).
/// </summary>
public sealed class SelectionPictureWidget : IHudWidget, ISelectionPictureHud
{
    public const string ElementName = "selectionPicture";

    TextureRect? noSelection, preview;

    /// <summary>
    /// The selection picture's render.
    /// </summary>
    public SelectionPreview? Render { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var ui = hud.Ui;
        var rc = hud.Frame.Render;
        var selection = hud.Frame.Root!.Child("selection");
        var picture = hud.Top("picture");
        if (ui.Picture(selection.Attr("noSelectionTexture"), selection.Attr("noSelectionMapping")) is { } none)
        {
            var nothing = new TextureRect
            {
                Name = "noSelection", Texture = none, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore,
            };
            nothing.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            picture.AddChild(nothing);
            picture.MoveChild(nothing, 0);
            nothing.Material = HudFrame.MaskedMaterial(rc, hud.Element.Child("shape"), picture.Size);
            noSelection = nothing;
        }
        // the selected object's picture (Shape::BindTexture S 004a86d0: the whole render texture, through the shape's mask)
        preview = new TextureRect
        {
            Name = "preview", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.Scale,
            MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false,
            Material = HudFrame.MaskedMaterial(rc, hud.Element.Child("shape"), picture.Size),
        };
        preview.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        picture.AddChild(preview);
        picture.MoveChild(preview, noSelection is null ? 0 : 1);
        // the selected object drawn once per selection
        var render = Render = new SelectionPreview(hud.Match.Renderer, hud.Build.Selection);
        hud.Frame.AddChild(render);
        preview.Texture = render.GetTexture();
        render.Changed += showing =>
        {
            if (showing) preview.Visible = true;
            else if (noSelection is not null) preview.Visible = false;
        };
        hud.Offer<ISelectionPictureHud>(this);
    }
}

/// <summary>
/// <c>selectionBorder</c> under <c>selectionPicture</c> (<c>Game::SetupHud</c> S 005ed700), the parent of <c>btBack</c>,
/// <c>btForward</c>, <c>btSettings</c> and <c>btStatistics</c>.
/// </summary>
public sealed class SelectionBorderWidget : IHudWidget
{
    public const string ElementName = "selectionBorder";

    public void Build(HudWidgetContext hud) => hud.Under(SelectionPictureWidget.ElementName, "picture");
}

/// <summary>
/// <c>btStatistics</c> under <c>selectionBorder</c> (<c>Game::SetupHud</c> S 005ed700): its click and its hotkey emit
/// <see cref="HudFrame.StatisticsAction"/> (<c>Game::OnButtonClick</c> S 005eb850 → <c>ToggleStatisticPanel</c> S 005eb780),
/// and the statistics panel over the frame (<see cref="StatisticsPanel"/>), which takes the records' samples. Built after
/// the message list, so the panel lies where the frame attached it before.
/// </summary>
public sealed class StatisticsButtonWidget : IHudWidget, IStatisticsHud
{
    public const string ElementName = "btStatistics";

    HudFrame? frame;
    Action? key;

    /// <summary>
    /// The statistics panel.
    /// </summary>
    public StatisticsPanel? Panel { get; private set; }

    public void Build(HudWidgetContext hud)
    {
        var c = hud.Match;
        frame = hud.Frame;
        hud.Under(SelectionBorderWidget.ElementName, "roundingamebutton");
        var intents = hud.Intents;
        hud.Press(() => intents.Emit(HudFrame.StatisticsAction));
        hud.KeyAction(HudFrame.StatisticsAction);
        key = () => intents.Emit(HudFrame.StatisticsAction);
        var statistics = Panel = new StatisticsPanel(hud.Ui, c.Render.Document(StatisticsPanel.LayoutFile), c.Host, c.Local, c.Colours, c.Icons, c.Players, c.MapInfo);
        hud.Frame.AddChild(statistics);
        // a building row's click (StatsBuilding::OnButtonClick S 00643a90): Selection::ResetHandles and SelectBuilding, the
        // building's cell into the menu selection, RefreshFromGameSelection(0, 1): no panel, the camera to the cell
        var build = hud.Build;
        var view = c.View;
        statistics.BuildingChosen += (id, cell) =>
        {
            build.Selection.SelectGame(new Selection.SelectionTarget(Selection.GameSelection.Building, id));
            build.Selection.SetCell(cell);
            build.Selection.RefreshFromGame(refreshPanel: false);
            view.FocusCell(cell);
        };
        hud.Offer<IStatisticsHud>(this);
    }

    public bool Key(InputEvent e)
    {
        // the hotkeys click their buttons while they are shown and enabled (HandleHotkey S 0049ffc0): uiClick0 first
        if (!e.IsActionPressed(HudFrame.StatisticsAction)) return false;
        frame?.HotkeyClick(ElementName);
        key?.Invoke();
        return true;
    }

    public void Note(SimEvent e, int tick)
    {
        if (e is StatisticsSampled ss) Panel?.Note(ss);
    }
}
