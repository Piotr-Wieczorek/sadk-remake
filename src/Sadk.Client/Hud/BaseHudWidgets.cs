using Core.Game.Rendering.Hud.Sacrifices;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The base game's HUD widgets (<see cref="HudWidgets"/>), registered by core.game's client entry: the widgets
/// <c>Game::SetupHud</c> S 005ed700 attaches, in its order and under the parents it gives them (read in the disassembly of
/// S 005ed700), with the panels the remake puts over the frame where it attached them:
/// <list type="table">
/// <item><term>100 <c>selectionPicBG</c></term><description><see cref="SelectionBackgroundWidget"/>, under the HUD root</description></item>
/// <item><term>110 <c>selectionPicture</c></term><description><see cref="SelectionPictureWidget"/>, under the HUD root, with
/// the selection's render</description></item>
/// <item><term>120 <c>selectionBorder</c></term><description><see cref="SelectionBorderWidget"/>, under <c>selectionPicture</c></description></item>
/// <item><term>130 <c>btBack</c>, 140 <c>btForward</c></term><description><see cref="HudButtonWidget"/> under
/// <c>selectionBorder</c>, drawn disabled (cycling the selection, S 005eb850, is missing)</description></item>
/// <item><term>150 <c>btSettings</c></term><description><see cref="HudButtonWidget"/> under <c>selectionBorder</c>:
/// <c>core.game.settings</c> (L)</description></item>
/// <item><term>160 <c>btTutorial</c></term><description><see cref="TutorialButtonWidget"/>, the layout's child of
/// <c>selectionPicture</c>, hidden until the first tutorial page: the tutorial panel</description></item>
/// <item><term>200 <c>miniMap</c></term><description><see cref="MinimapWidget"/>, under the HUD root</description></item>
/// <item><term>210 <c>miniMapBorder</c></term><description><see cref="MinimapBorderWidget"/>, under the minimap</description></item>
/// <item><term>220..240 <c>btInfoMap1..3</c></term><description><see cref="HudButtonWidget"/> under <c>miniMapBorder</c>:
/// <c>core.game.infomap</c> (space), the overlay layers <c>core.game.infomap.productivity</c>, <c>.military</c> (M)</description></item>
/// <item><term>250 <c>btSpeed</c></term><description><see cref="SpeedButtonWidget"/> under <c>miniMapBorder</c>:
/// <c>core.game.cyclespeed</c> (V)</description></item>
/// <item><term>260 <c>btOptions</c></term><description><see cref="OptionsButtonWidget"/> under <c>miniMapBorder</c>: the
/// options (O)</description></item>
/// <item><term>300 <c>messages</c></term><description><see cref="MessagesWidget"/>, under the HUD root</description></item>
/// <item><term>310 <c>btStatistics</c></term><description><see cref="StatisticsButtonWidget"/> under <c>selectionBorder</c>,
/// with the statistics panel over the frame</description></item>
/// <item><term>320 <c>goodInfoPanel</c></term><description><see cref="GoodsBarWidget"/>, under the HUD root</description></item>
/// <item><term>330 <c>cbMessages</c></term><description><see cref="MessageFilterWidget"/>, under the HUD root</description></item>
/// <item><term>340 <c>cbMenu</c></term><description><see cref="GameMenuWidget"/>, under the HUD root, with the load, save and
/// leave panels</description></item>
/// <item><term>350 <c>sacrificetargetpanel</c></term><description><see cref="SacrificeTargetsWidget"/>, over the frame</description></item>
/// <item><term>360 <c>sacrificePanel</c></term><description><see cref="SacrificeBarWidget"/>, under the HUD root</description></item>
/// <item><term>370 <c>sacrificestartedeffect</c></term><description><see cref="SacrificeEffectWidget"/>, under the HUD root</description></item>
/// <item><term>400 <c>questlog</c></term><description><see cref="QuestLogWidget"/>, under the HUD root, hidden</description></item>
/// <item><term>410 <c>btQuests</c></term><description><see cref="QuestsButtonWidget"/>, the layout's child of
/// <c>miniMapBorder</c>: the quest log</description></item>
/// <item><term>420 <c>questInfo</c></term><description><see cref="QuestLinesWidget"/>, under the HUD root</description></item>
/// <item><term>430 <c>chat</c></term><description><see cref="ChatWidget"/>, under the HUD root</description></item>
/// <item><term>440 <c>tutorial</c></term><description><see cref="TutorialWidget"/>, under the HUD root, hidden</description></item>
/// <item><term>500 <c>playerComponents</c></term><description><see cref="PlayerComponentsWidget"/>, under the HUD root, hidden:
/// the local player's components (the remake's own element, core.game's <c>patches/component-panels.xml</c>)</description></item>
/// <item><term>510 <c>btComponents</c></term><description><see cref="ComponentsButtonWidget"/>, in the top bar: the player's
/// components (the remake's own)</description></item>
/// <item><term>520 <c>worldComponents</c></term><description><see cref="WorldComponentsWidget"/>, the quest log's child: the
/// world's components (the remake's own)</description></item>
/// </list>
/// The order is the frame's drawing order: <c>btStatistics</c> is built after the message list, so its panel lies over the
/// list as before, and stays the fourth child of <c>selectionBorder</c>. What a widget needs built before it it names as its
/// anchor (<c>after:</c>): the buttons the border or the frame they sit in (<c>selectionBorder</c>, <c>miniMapBorder</c>), each
/// border its picture, <c>btStatistics</c> the message list it draws over, <c>btQuests</c> the quest log it opens,
/// <c>tutorial</c> the chat it keeps closed; so a mod's widget that goes between two base widgets by order stays out of a
/// dependency's way. What the widgets reach of one another at run time they ask the frame's services for
/// (<see cref="HudFrame.Services"/>: <see cref="IMinimapHud"/>, <see cref="IMessagesHud"/>, <see cref="IGameMenuHud"/>, …). A mod's
/// widget with a higher order is drawn above them; one under a base widget's name replaces it, and offers the base one's
/// interface when the others should go on reaching it.
/// </summary>
public static class BaseHudWidgets
{
    /// <summary>
    /// Registers the base game's widgets (core.game's client entry).
    /// </summary>
    public static void Register(Sadk.Engine.Mods.Registrar to)
    {
        const string border = SelectionBorderWidget.ElementName, minimapBorder = MinimapBorderWidget.ElementName;
        to.Register(HudWidgets.Registry, SelectionBackgroundWidget.ElementName, () => new SelectionBackgroundWidget(), 100);
        to.Register(HudWidgets.Registry, SelectionPictureWidget.ElementName, () => new SelectionPictureWidget(), 110);
        to.Register(HudWidgets.Registry, border, () => new SelectionBorderWidget(), 120, after: SelectionPictureWidget.ElementName);
        to.Register(HudWidgets.Registry, "btBack", () => new HudButtonWidget(border, null), 130, after: border);
        to.Register(HudWidgets.Registry, "btForward", () => new HudButtonWidget(border, null), 140, after: border);
        to.Register(HudWidgets.Registry, "btSettings", () => new HudButtonWidget(border, Panels.IngameSettingsPanel.SettingsAction), 150, after: border);
        to.Register(HudWidgets.Registry, TutorialWidget.ButtonName, () => new TutorialButtonWidget(), 160);
        to.Register(HudWidgets.Registry, MinimapWidget.ElementName, () => new MinimapWidget(), 200);
        to.Register(HudWidgets.Registry, minimapBorder, () => new MinimapBorderWidget(), 210, after: MinimapWidget.ElementName);
        to.Register(HudWidgets.Registry, "btInfoMap1", () => new HudButtonWidget(minimapBorder, BuildMode.BuildController.InfoMapAction), 220, after: minimapBorder);
        to.Register(HudWidgets.Registry, "btInfoMap2", () => new HudButtonWidget(minimapBorder, BuildMode.BuildController.ProductivityAction), 230, after: minimapBorder);
        to.Register(HudWidgets.Registry, "btInfoMap3", () => new HudButtonWidget(minimapBorder, BuildMode.BuildController.MilitaryAction), 240, after: minimapBorder);
        to.Register(HudWidgets.Registry, SpeedButtonWidget.ElementName, () => new SpeedButtonWidget(), 250, after: minimapBorder);
        to.Register(HudWidgets.Registry, OptionsButtonWidget.ElementName, () => new OptionsButtonWidget(), 260, after: minimapBorder);
        to.Register(HudWidgets.Registry, MessagesWidget.ElementName, () => new MessagesWidget(), 300);
        to.Register(HudWidgets.Registry, StatisticsButtonWidget.ElementName, () => new StatisticsButtonWidget(), 310, after: MessagesWidget.ElementName);
        to.Register(HudWidgets.Registry, GoodsBarWidget.ElementName, () => new GoodsBarWidget(), 320);
        to.Register(HudWidgets.Registry, MessageFilterWidget.ElementName, () => new MessageFilterWidget(), 330);
        to.Register(HudWidgets.Registry, GameMenuWidget.ElementName, () => new GameMenuWidget(), 340);
        to.Register(HudWidgets.Registry, SacrificeTargetsWidget.ElementName, () => new SacrificeTargetsWidget(), 350);
        to.Register(HudWidgets.Registry, SacrificeBarWidget.ElementName, () => new SacrificeBarWidget(), 360);
        to.Register(HudWidgets.Registry, SacrificeEffectWidget.ElementName, () => new SacrificeEffectWidget(), 370);
        to.Register(HudWidgets.Registry, QuestLogWidget.ElementName, () => new QuestLogWidget(), 400);
        to.Register(HudWidgets.Registry, QuestsButtonWidget.ElementName, () => new QuestsButtonWidget(), 410, after: QuestLogWidget.ElementName);
        to.Register(HudWidgets.Registry, QuestLinesWidget.ElementName, () => new QuestLinesWidget(), 420);
        to.Register(HudWidgets.Registry, ChatWidget.ElementName, () => new ChatWidget(), 430);
        to.Register(HudWidgets.Registry, TutorialWidget.ElementName, () => new TutorialWidget(), 440, after: ChatWidget.ElementName);
        // the remake's own: the components' panels (core.game's patches/component-panels.xml; docs/remake/mod-api.md §5.6)
        to.Register(HudWidgets.Registry, PlayerComponentsWidget.ElementName, () => new PlayerComponentsWidget(), 500);
        to.Register(HudWidgets.Registry, ComponentsButtonWidget.ElementName, () => new ComponentsButtonWidget(), 510, after: PlayerComponentsWidget.ElementName);
        to.Register(HudWidgets.Registry, WorldComponentsWidget.ElementName, () => new WorldComponentsWidget(), 520, after: QuestLogWidget.ElementName);
    }
}
