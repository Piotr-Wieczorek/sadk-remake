using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Intents;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.BuildMode;

/// <summary>
/// The build mode's selection interface (<see cref="BuildController"/>, ingame-ui.md §3.6, §3.7): the info box of the selection
/// (<see cref="InfoBoxView"/>), the action panel at the cursor (<see cref="ActionPanelView"/>), the world hover tooltip
/// (<see cref="WorldTooltip"/>) and the rich tips' source, wired to the menu selection (<see cref="MenuSelection"/>).
/// </summary>
public sealed class SelectionController
{
    readonly Node owner;
    readonly MenuSelection selection;
    readonly IMatchHost host;
    readonly int local;
    readonly SelectionLayout layout;
    readonly InfoBoxView box;
    readonly ActionPanelView? panel;

    /// <param name="owner">the node whose viewport the mouse is read in and whose match the rich tips belong to (the build mode)</param>
    /// <param name="ui">the HUD's root the box, the panel and the tooltip go under, in this order</param>
    /// <param name="selection">the menu selection shown</param>
    /// <param name="layout">the info boxes' and the action panel's layout (<c>menuingame.xml</c>)</param>
    /// <param name="renderer">the match's map renderer (the box's unit pictures)</param>
    /// <param name="host">the tick driver whose world's views are read</param>
    /// <param name="intents">where the action panel's clicks go</param>
    /// <param name="local">the local player</param>
    /// <param name="iconConfig">the match's <c>iconconfig.xml</c></param>
    /// <param name="boxUi">the boxes' builder (<c>templates.xml</c>), shared with the build menu</param>
    /// <param name="frame">the layout's <c>infoboxes</c> element (the fade and move times)</param>
    /// <param name="fadeIn">the boxes' <c>fadeInTime</c></param>
    /// <param name="probe">the world hover tooltip's probe (<see cref="WorldPointer.Probe"/>)</param>
    /// <param name="tribe">the local player's tribe (the match's roster)</param>
    public SelectionController(Node owner, Control ui, MenuSelection selection, SelectionLayout layout, MapRenderer renderer, IMatchHost host,
                               IntentEmitter intents, int local, Panels.IconConfig iconConfig, UiBuilder boxUi, System.Xml.Linq.XElement? frame,
                               float fadeIn, Func<HoverTip?> probe, Func<TribeDef?> tribe)
    {
        this.owner = owner;
        this.selection = selection;
        this.host = host;
        this.local = local;
        this.layout = layout;
        var rc = renderer.Context;
        var goodIcons = iconConfig.Goods;
        box = new InfoBoxView(layout, iconConfig.Buildings, goodIcons, rc.Texture, fadeIn, boxUi);
        // the rich tips (TooltipCache S 0062bfd0): for the local player's tribe, with the goods' icons of iconconfig.xml
        var tipUi = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        RichTips.Use(owner, new RichTipSource(tipUi, selection, tribe, good => tipUi.Picture(goodIcons.Of(good.Name))));
        box.Selection = selection;
        box.Renderer = renderer;
        // the frame's out times (InfoBox::LoadFromXml S 00631310; the shipped 0.2 / 0.3, the constructor's too)
        box.FadeOutTime = BuildController.LayoutSeconds(frame, "fadeOutTime", BuildController.InfoBoxFadeTime);
        box.MoveOutTime = BuildController.LayoutSeconds(frame, "moveOutTime", BuildController.InfoBoxMoveTime);
        box.CloseRequested += () => selection.Reset();
        box.GoodClicked += good => selection.ToggleGoodFlag(good);
        box.UnitFocusRequested += FocusUnit;
        ui.AddChild(box);
        if (layout.Panel is { } panelLayout)
        {
            panel = new ActionPanelView(panelLayout, selection, rc.Texture, b => intents.Emit("core.game.action", ("button", b), ("click", true)),
                new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture), UnavailableMaterial(rc));
            // the panel's right press returns 0 (S 005f06f0): the in-game screen's right click runs next (S 005eab40 → S 00617bc0)
            panel.RightClickPassed += () => RightClickPassed?.Invoke();
            ui.AddChild(panel);
        }
        // SetSelectionKind S 00616f40: the panel opens at the cursor with the box's focused button for the smart cursor
        selection.PanelRequested += () => panel?.OpenAt(ClickScreen ?? owner.GetViewport().GetMousePosition(), ActionPanelRules.FocusButton(layout, selection.Kind));
        selection.PanelClosed += () => panel?.CloseUnlessConfirming();
        // the world hover tooltip, over every HUD widget (UpdateWorldHoverTooltip S 005ef740)
        Tooltip = new WorldTooltip(probe, boxUi);
        ui.AddChild(Tooltip);
        selection.Sound += Sadk.Presentation.Audio.UiSounds.Play;
    }

    /// <summary>
    /// The info box shown (not the build menu).
    /// </summary>
    public InfoBoxView Box => box;

    /// <summary>
    /// The action panel; null when the layout has none.
    /// </summary>
    public ActionPanelView? Panel => panel;

    /// <summary>
    /// The world hover tooltip.
    /// </summary>
    public WorldTooltip Tooltip { get; }

    /// <summary>
    /// The screen point of the last click on the world, where the action panel opens (null: at the mouse).
    /// </summary>
    public Vector2? ClickScreen { get; set; }

    /// <summary>
    /// Moves the camera to a cell (the match's <c>FocusCell</c>: <c>Camera::FocusOnCell</c> S 00785fe0); set by the match.
    /// </summary>
    public Action<MapPos>? FocusCell { get; set; }

    /// <summary>
    /// The action panel passed a right press on (the in-game screen's right click runs next).
    /// </summary>
    public event Action? RightClickPassed;

    /// <summary>
    /// <c>GoodButton::OnClicked</c> S 0062fe50: the action panel closes (<c>ActionButtonPanel::CloseUnlessConfirming</c>
    /// S 005f0510, before the unique is looked at), then a usable unique has the camera jump to its cell
    /// (<c>nMenu_FocusCameraOnUnique</c> S 00648de0, <see cref="GoodButtonCellQuery"/>). The selection stays. The click
    /// sound and the parent's <c>OnChildClicked</c> are the button's own (<see cref="UiButton"/>, the store's toggle).
    /// <para>
    /// [TODO] S 00648de0: the map object's render instance of the unique (<c>GetInstanceByUnique</c> S 0068e0f0) pre-sets the
    /// camera's eye to its position (<c>Camera::SetEyePosition</c> S 00784f10; the eye's z is the only part that survives the
    /// next view solve, [inferred]). [TODO] S 00648de0: the second <c>CloseUnlessConfirming</c> after a focus restarts the
    /// 0.2 s fade; here the panel's fade runs once.
    /// </para>
    /// </summary>
    void FocusUnit(EntityId? unit)
    {
        panel?.CloseUnlessConfirming();
        // the unique's cell is the world's to say: the camera jumps with the answer, a frame later
        if (unit is { IsValid: true })
            selection.Ask(new GoodButtonCellQuery(unit), cell =>
            {
                if (!cell.IsNone) FocusCell?.Invoke(cell);
            });
    }

    /// <summary>
    /// A building made the selection from outside the world (<c>SacrificePanel::OnItemClicked</c> S 00624bd0, after
    /// <c>Selection::ResetHandles</c> and <c>Selection::SelectBuilding</c>): <c>MenuSelection::ResetAndRefresh(1)</c> S 00617db0 resets
    /// the menu selection (<c>ResetSelection</c> S 00615d10, the mode stays) and in mode 1 refreshes it from the building with the
    /// action panel at <paramref name="cursor"/> (<c>RefreshFromGameSelection</c> S 00617800); then, in every mode, the menu
    /// selection's cell becomes <paramref name="cell"/> (building <c>+0x20</c>/<c>+0x24</c>). The game's selection
    /// (<c>ai::game::Selection</c>, <c>Selection::SelectBuilding</c> S 005351b0) holds the building in every mode
    /// (<see cref="MenuSelection.GameTarget"/>), for its later readers; the build menu's own state of mode 2 is left as it is.
    /// </summary>
    public void SelectBuilding(EntityId building, MapPos cell, Vector2 cursor)
    {
        // [TODO] S 005eb850: two readers of the game selection (MenuSelection.GameTarget) are not built: btBack/btForward
        // (nMenu::Game::OnButtonClick -> Selection::CycleSameTypeBuilding S 00535300 / S 005354c0, then
        // RefreshFromGameSelection(0, 1) S 00617800; HudFrame draws them disabled) and NVillage::System::RemoveBuilding
        // S 00559e00 (S 005350e0, S 00535220).
        ClickScreen = cursor;
        selection.SelectGame(new SelectionTarget(GameSelection.Building, building));
        selection.ResetAndRefresh(refreshPanel: true);
        selection.SetCell(cell);
    }

    /// <summary>
    /// The selection changed: the info box and the action panel follow.
    /// </summary>
    public void Refresh()
    {
        RefreshBox();
        panel?.Refresh();
    }

    /// <summary>
    /// The info box's contents for the selection now (every frame and after a change): hidden for no selection and for build
    /// placement's box (the build menu, which has no shown instance here: <see cref="IInfoBox.Open"/>).
    /// </summary>
    public void RefreshBox()
    {
        // a box without a shown instance (the create-building box is the build menu's) hides the view
        if (selection.Box is not { } info)
        {
            if (box.Visible) box.Hide();
            return;
        }
        box.Show(info, layout.Box(info.Element), host, host.World, selection.Target, local);
    }

    /// <summary>
    /// Whether an action button's hotkey clicks its button now: the panel shows it enabled (<c>ActionButton::OnClick</c>
    /// S 006243c0 → <c>Button::OnClicked</c>).
    /// </summary>
    public bool HotkeyClicks(int button) => panel is not null && panel.IsVisibleInTree() && panel.Button(button).Enabled;

    /// <summary>
    /// The material of an unavailable action button's icon (<see cref="ActionPanelView.UnavailableShader"/>); null when the shader
    /// does not load (the panel then dims the icon).
    /// </summary>
    static ShaderMaterial? UnavailableMaterial(RenderContext rc)
    {
        try
        {
            return new ShaderMaterial { Shader = rc.Assets.Load<Shader>(ActionPanelView.UnavailableShader, AssetKinds.Shader) };
        }
        catch (AssetLoadException e)
        {
            GD.PrintErr($"core.game.select: {ActionPanelView.UnavailableShader}: {e.Message}; unavailable actions dimmed instead");
            return null;
        }
    }
}
