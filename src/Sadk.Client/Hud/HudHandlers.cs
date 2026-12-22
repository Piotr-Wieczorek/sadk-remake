using Godot;
using Sadk.Engine.Intents;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// The frame's intents, what a player's click does: <c>core.game.statistics {series?, tab?}</c> opens or closes the statistics
/// panel (<c>btStatistics</c>; a series 0..7 opens it on that category, a tab 0..3 on that page), <c>core.game.quests</c> shows or
/// hides the quest log (<c>btQuests</c>), <c>core.game.components</c> the local player's components panel (<c>btComponents</c>),
/// and the in-game menu's entries (<see cref="GameMenu"/>). The intents that click a
/// widget's parts for an unattended run are <see cref="HudTestHandlers"/>'.
/// </summary>
public sealed class HudHandlers
{
    readonly IntentEmitter intents;

    public HudHandlers(IntentEmitter intents) => this.intents = intents;

    /// <summary>
    /// The match's game screen frame, bound by the HUD's installer while the match runs.
    /// </summary>
    internal MatchBinding<HudFrame> Frame { get; } = new();

    [Handler("core.game.statistics")]
    void Statistics(SeriesParams p)
    {
        if (Frame.Target?.Statistics is not { } s) return;
        if (p.Series >= 0 || p.Tab >= 0)
        {
            if (p.Series >= 0) s.Choose(p.Series);
            if (p.Tab >= 0) s.ShowTab(p.Tab);
            if (!s.Visible || s.Fading) s.Open();
        }
        else s.Toggle();
        GD.Print($"core.game.statistics: {(s.Visible ? $"open, tab {s.Tab}, series {s.Category}, shown players {string.Join(",", s.ShownPlayers)}" : "closed")}");
    }

    /// <summary>
    /// <c>core.game.quests</c>: a click on <c>btQuests</c> (the quest log shown or hidden).
    /// </summary>
    [Handler("core.game.quests")]
    void Quests() => Frame.Target?.ToggleQuestLog();

    /// <summary>
    /// <c>core.game.components</c>: a click on <c>btComponents</c> (the local player's components panel shown or hidden; the
    /// remake's own, docs/remake/mod-api.md §5.6).
    /// </summary>
    [Handler("core.game.components")]
    void Components() => Frame.Target?.Services.Get<IComponentPanelHud>()?.Toggle();

    // The in-game menu's entries (Game::OnMenuComboSelected S 005eb310, by the entry's user value; ingame-ui.md §3.8.8). Each
    // first hides the menu's other panels at once (vtbl+0x28) and fades a shown options panel out.

    /// <summary>
    /// <c>core.game.gamemenu.save</c>, <c>cbMenu</c>'s <c>!Save</c> (user value 0): the load panel hidden at once and a shown
    /// options panel faded out, the save panel toggled (<see cref="LoadSavePanel"/> in the save mode).
    /// </summary>
    [Handler(GameMenu.Save)]
    void MenuSave()
    {
        if (Frame.Target?.GameMenu is not { } m) return;
        if (m.LoadPanel is { Visible: true } load) load.HideNow();
        intents.Emit(OptionsHide);
        m.SavePanel?.Toggle();
    }

    /// <summary>
    /// <c>core.game.gamemenu.load</c>, <c>!Load</c> (user value 1): the save panel hidden at once and a shown options panel faded
    /// out, the load panel toggled.
    /// </summary>
    [Handler(GameMenu.Load)]
    void MenuLoad()
    {
        if (Frame.Target?.GameMenu is not { } m) return;
        if (m.SavePanel is { Visible: true } save) save.HideNow();
        intents.Emit(OptionsHide);
        m.LoadPanel?.Toggle();
    }

    /// <summary>
    /// <c>core.game.gamemenu.options</c>, <c>!Options</c> (user value 2): the load and the save panel hidden at once, the options
    /// panel faded out when shown, else shown (<c>Game::SetOptionsPanelVisible</c> S 005eac90, the <c>nMenu::OptionsPanel</c> of
    /// <c>menuoptions.xml</c>, faded over 0.2 s; <c>core.game.options.toggle</c>).
    /// </summary>
    [Handler(GameMenu.Options)]
    void MenuOptions()
    {
        if (Frame.Target?.GameMenu is not { } m) return;
        HidePanels(m);
        intents.Emit("core.game.options.toggle");
    }

    /// <summary>
    /// <c>core.game.gamemenu.mainmenu</c>, <c>!Main Menu</c> (user value 3): the load and save panels hidden at once and a shown
    /// options panel faded out, the requester opened with type 2 (<see cref="Hud.Requester.ExitToTitle"/>).
    /// </summary>
    [Handler(GameMenu.MainMenu)]
    void MenuMainMenu() => AskLeave(Hud.Requester.ExitToTitle);

    /// <summary>
    /// <c>core.game.gamemenu.quit</c>, <c>!Quit</c> (user value 4): as <c>!Main Menu</c>, the requester with type 1
    /// (<see cref="Hud.Requester.ExitToDesktop"/>).
    /// </summary>
    [Handler(GameMenu.Quit)]
    void MenuQuit() => AskLeave(Hud.Requester.ExitToDesktop);

    const string OptionsHide = "core.game.options.hide";

    void AskLeave(int type)
    {
        if (Frame.Target?.GameMenu is not { } m) return;
        HidePanels(m);
        intents.Emit(OptionsHide);
        m.Requester?.Open(type);
    }

    static void HidePanels(IGameMenuHud m)
    {
        if (m.LoadPanel is { Visible: true } load) load.HideNow();
        if (m.SavePanel is { Visible: true } save) save.HideNow();
    }
}

/// <summary>
/// A statistics series and a page (−1 both: toggle without choosing).
/// </summary>
public sealed record SeriesParams(int Series = -1, int Tab = -1);

