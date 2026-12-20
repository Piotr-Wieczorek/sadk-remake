namespace Core.Game.Rendering;

/// <summary>
/// core.game's handler classes whose intents act on a match's parts (docs/remake/mods.md §11a.2): the mod's shared objects
/// of those classes, through which a match's installers bind the parts as the handlers' targets while the match runs
/// (<see cref="MatchBinding{T}"/>). Each <c>Bind…</c> returns what unbinds it.
/// </summary>
public sealed class MatchHandlers
{
    readonly Selection.SelectionHandlers selection;
    readonly BuildMode.BuildHandlers build;
    readonly Selection.SacrificeHandlers sacrifice;
    readonly Panels.SettingsHandlers settings;
    readonly Hud.HudHandlers hud;
    readonly Hud.HudTestHandlers hudTest;
    readonly Hud.Sacrifices.SacrificeBarHandlers sacrificeBar;
    readonly Hud.GameEndHandlers gameEnd;

    public MatchHandlers(Selection.SelectionHandlers selection, BuildMode.BuildHandlers build, Selection.SacrificeHandlers sacrifice,
                         Panels.SettingsHandlers settings, Hud.HudHandlers hud, Hud.HudTestHandlers hudTest,
                         Hud.Sacrifices.SacrificeBarHandlers sacrificeBar, Hud.GameEndHandlers gameEnd)
    {
        this.selection = selection;
        this.build = build;
        this.sacrifice = sacrifice;
        this.settings = settings;
        this.hud = hud;
        this.hudTest = hudTest;
        this.sacrificeBar = sacrificeBar;
        this.gameEnd = gameEnd;
    }

    /// <summary>
    /// The build mode as the target of the selection's, the build mode's and the sacrifice boxes' intents.
    /// </summary>
    public IDisposable BindBuild(BuildMode.BuildController target) =>
        Undo.All(selection.Build.Bind(target), build.Build.Bind(target), sacrifice.Build.Bind(target));

    /// <summary>
    /// The in-game settings panel as the target of <c>core.game.settings…</c>.
    /// </summary>
    public IDisposable BindSettings(Panels.IngameSettingsPanel target) => settings.Panel.Bind(target);

    /// <summary>
    /// The game screen's frame as the target of the frame's, its test clicks' and the sacrifice bar's intents.
    /// </summary>
    public IDisposable BindHud(Hud.HudFrame target) =>
        Undo.All(hud.Frame.Bind(target), hudTest.Frame.Bind(target), sacrificeBar.Frame.Bind(target));

    /// <summary>
    /// The end-of-game dialogs as the target of <c>core.game.gameend…</c>.
    /// </summary>
    public IDisposable BindGameEnd(Hud.GameEndDialog target) => gameEnd.Dialog.Bind(target);
}
