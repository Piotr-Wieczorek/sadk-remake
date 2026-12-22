using Core.Game.Rendering.Hud.Sacrifices;
using Core.Game.Rendering.Messages;
using Core.Game.Rendering.Minimap;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Hud;

// The services the base game's HUD widgets offer in the frame's services (HudFrame.Services, mods.md §14.5): what the other
// widgets, the panels and the handlers ask for, by interface, so a widget replaced by name keeps them working when the
// replacement offers the same interface. Each is offered by the widget of its layout element when it is built.

/// <summary>
/// The minimap (<c>miniMap</c>, <see cref="MinimapWidget"/>): what the message list's symbols, the map script's symbols and the
/// minimap's intents reach.
/// </summary>
[ModApi(Since = "0.4")]
public interface IMinimapHud
{
    /// <summary>The minimap's view.</summary>
    MinimapView? View { get; }
}

/// <summary>
/// The message list (<c>messages</c>, <see cref="MessagesWidget"/>): what the filter drop-down and the message intents reach.
/// </summary>
[ModApi(Since = "0.4")]
public interface IMessagesHud
{
    /// <summary>The message list's view.</summary>
    MessageListView? View { get; }
}

/// <summary>
/// The statistics panel (<c>btStatistics</c>, <see cref="StatisticsButtonWidget"/>): what the statistics' intents and the end
/// dialogs show.
/// </summary>
[ModApi(Since = "0.4")]
public interface IStatisticsHud
{
    /// <summary>The statistics panel.</summary>
    StatisticsPanel? Panel { get; }
}

/// <summary>
/// The selection picture's render (<c>selectionPicture</c>, <see cref="SelectionPictureWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface ISelectionPictureHud
{
    /// <summary>The render of the selected object.</summary>
    SelectionPreview? Render { get; }
}

/// <summary>
/// The goods bar (<c>goodInfoPanel</c>, <see cref="GoodsBarWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface IGoodsBarHud
{
    /// <summary>The goods bar.</summary>
    GoodsBar? Bar { get; }
}

/// <summary>
/// The message filters (<c>cbMessages</c>, <see cref="MessageFilterWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface IMessageFilterHud
{
    /// <summary>The drop-down.</summary>
    HudDropDown? DropDown { get; }
}

/// <summary>
/// The in-game menu (<c>cbMenu</c>, <see cref="GameMenuWidget"/>) with the panels its entries open: what the menu's intents
/// (<see cref="GameMenu"/>) act on.
/// </summary>
[ModApi(Since = "0.4")]
public interface IGameMenuHud
{
    /// <summary>The drop-down.</summary>
    HudDropDown? DropDown { get; }
    /// <summary>The load panel of <c>!Load</c>.</summary>
    LoadSavePanel? LoadPanel { get; }
    /// <summary>The save panel of <c>!Save</c>.</summary>
    LoadSavePanel? SavePanel { get; }
    /// <summary>The requester of <c>!Main Menu</c> and <c>!Quit</c>.</summary>
    Requester? Requester { get; }
    /// <summary>The entries offered now, by name, in their order (<see cref="GameMenu.Registry"/>).</summary>
    IReadOnlyList<string> Offered { get; }
    /// <summary>The entries asked again whether they are offered and enabled (a change of the match's state).</summary>
    void Refresh();
}

/// <summary>
/// The panel of the local player's components (<c>playerComponents</c>, <see cref="PlayerComponentsWidget"/>; a remake addition,
/// docs/remake/mod-api.md §5.6): what its top bar button (<c>btComponents</c>) opens and shows itself by.
/// </summary>
[ModApi(Since = "0.4")]
public interface IComponentPanelHud
{
    /// <summary>What the panel shows and asks.</summary>
    Core.Game.Rendering.Selection.ComponentPanelModel? Model { get; }
    /// <summary>Whether the panel is shown.</summary>
    bool IsOpen { get; }
    /// <summary>The panel shown, or hidden when it is.</summary>
    void Toggle();
    /// <summary>Shows the components of another player (a spectator's choice); the local player's at the start.</summary>
    void Show(int player);
}

/// <summary>
/// The quest log (<c>questlog</c>, <see cref="QuestLogWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface IQuestLogHud
{
    /// <summary>The quest log.</summary>
    QuestLogPanel? Panel { get; }
    /// <summary>The quest log shown, or hidden when it is.</summary>
    void Toggle();
}

/// <summary>
/// The quest lines (<c>questInfo</c>, <see cref="QuestLinesWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface IQuestLinesHud
{
    /// <summary>The quest lines.</summary>
    QuestInfoPanel? Panel { get; }
}

/// <summary>
/// The sacrifice target chooser (<c>sacrificetargetpanel</c>, <see cref="SacrificeTargetsWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface ISacrificeTargetsHud
{
    /// <summary>The target chooser.</summary>
    SacrificeTargetPanel? Panel { get; }
    /// <summary>Opens the chooser for a site at the cursor, as action 22 does.</summary>
    void Open(EntityId site);
}

/// <summary>
/// The sacrifice bar (<c>sacrificePanel</c>, <see cref="SacrificeBarWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface ISacrificeBarHud
{
    /// <summary>The sacrifice bar.</summary>
    SacrificeBar? Bar { get; }
}

/// <summary>
/// The picture played when a sacrifice starts (<c>sacrificestartedeffect</c>, <see cref="SacrificeEffectWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface ISacrificeEffectHud
{
    /// <summary>The effect.</summary>
    SacrificeStartedEffect? Effect { get; }
}

/// <summary>
/// The chat (<c>chat</c>, <see cref="ChatWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface IChatHud
{
    /// <summary>The chat.</summary>
    ChatPanel? Panel { get; }
}

/// <summary>
/// The tutorial panel (<c>tutorial</c>, <see cref="TutorialWidget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public interface ITutorialHud
{
    /// <summary>The panel.</summary>
    TutorialPanel? Panel { get; }
}
