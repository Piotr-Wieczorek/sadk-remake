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
/// <item><term>160 <c>btTutorial</c></term><description><see cref="HudButtonWidget"/>, the layout's child of
/// <c>selectionPicture</c>, drawn disabled (the tutorial panel, S 005daa30, is missing)</description></item>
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
/// </list>
/// The order is the frame's drawing order: <c>btStatistics</c> is built after the message list, so its panel lies over the
/// list as before, and stays the fourth child of <c>selectionBorder</c>. A mod's widget with a higher order is drawn above
/// them; one under a base widget's name replaces it.
/// </summary>
public static class BaseHudWidgets
{
    /// <summary>
    /// Registers the base game's widgets; the registrations go to core.game's context.
    /// </summary>
    public static IDisposable[] Register()
    {
        const string border = SelectionBorderWidget.ElementName, minimapBorder = MinimapBorderWidget.ElementName;
        return new[]
        {
            HudWidgets.Register(SelectionBackgroundWidget.ElementName, 100, () => new SelectionBackgroundWidget()),
            HudWidgets.Register(SelectionPictureWidget.ElementName, 110, () => new SelectionPictureWidget()),
            HudWidgets.Register(border, 120, () => new SelectionBorderWidget()),
            HudWidgets.Register("btBack", 130, () => new HudButtonWidget(border, null)),
            HudWidgets.Register("btForward", 140, () => new HudButtonWidget(border, null)),
            HudWidgets.Register("btSettings", 150, () => new HudButtonWidget(border, Panels.IngameSettingsPanel.SettingsAction)),
            HudWidgets.Register(TutorialWidget.ButtonName, 160, () => new TutorialButtonWidget()),
            HudWidgets.Register(MinimapWidget.ElementName, 200, () => new MinimapWidget()),
            HudWidgets.Register(minimapBorder, 210, () => new MinimapBorderWidget()),
            HudWidgets.Register("btInfoMap1", 220, () => new HudButtonWidget(minimapBorder, BuildMode.BuildController.InfoMapAction)),
            HudWidgets.Register("btInfoMap2", 230, () => new HudButtonWidget(minimapBorder, BuildMode.BuildController.ProductivityAction)),
            HudWidgets.Register("btInfoMap3", 240, () => new HudButtonWidget(minimapBorder, BuildMode.BuildController.MilitaryAction)),
            HudWidgets.Register(SpeedButtonWidget.ElementName, 250, () => new SpeedButtonWidget()),
            HudWidgets.Register(OptionsButtonWidget.ElementName, 260, () => new OptionsButtonWidget()),
            HudWidgets.Register(MessagesWidget.ElementName, 300, () => new MessagesWidget()),
            HudWidgets.Register(StatisticsButtonWidget.ElementName, 310, () => new StatisticsButtonWidget()),
            HudWidgets.Register(GoodsBarWidget.ElementName, 320, () => new GoodsBarWidget()),
            HudWidgets.Register(MessageFilterWidget.ElementName, 330, () => new MessageFilterWidget()),
            HudWidgets.Register(GameMenuWidget.ElementName, 340, () => new GameMenuWidget()),
            HudWidgets.Register(SacrificeTargetsWidget.ElementName, 350, () => new SacrificeTargetsWidget()),
            HudWidgets.Register(SacrificeBarWidget.ElementName, 360, () => new SacrificeBarWidget()),
            HudWidgets.Register(SacrificeEffectWidget.ElementName, 370, () => new SacrificeEffectWidget()),
            HudWidgets.Register(QuestLogWidget.ElementName, 400, () => new QuestLogWidget()),
            HudWidgets.Register(QuestsButtonWidget.ElementName, 410, () => new QuestsButtonWidget()),
            HudWidgets.Register(QuestLinesWidget.ElementName, 420, () => new QuestLinesWidget()),
            HudWidgets.Register(ChatWidget.ElementName, 430, () => new ChatWidget()),
            HudWidgets.Register(TutorialWidget.ElementName, 440, () => new TutorialWidget()),
        };
    }
}
