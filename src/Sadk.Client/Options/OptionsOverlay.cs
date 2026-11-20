using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Engine.Settings;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// <c>core.game.options {tab?}</c>, which <c>engine.options</c> is routed to: the original's options panel
/// (<see cref="OptionsPanel"/>) over the current mode, from the main menu's <c>!SETTINGS</c>, the game menu's <c>!Options</c>
/// (<c>cbMenu</c>), the game screen's <c>btOptions</c> and its key O, and the map view's button, as the original opens the one
/// panel from its main menu (<c>Main::ShowOptionsPanel</c> S 005de880) and its game screen (<c>Game::SetOptionsPanelVisible</c>
/// S 005eac90). <c>tab</c> shows a tab (a tab's id such as <c>graphics</c>, <c>keys</c>, <c>game</c>, an alias of
/// <see cref="EngineOptions.TabAliases"/>, a section's id or a group's name).
/// Not modal: as the original's panel, which is a child of the screen, it covers only its frame.
/// <para>
/// A new panel at every opening, freed once it has faded out, as the game screen does (S 005efea0; the main menu keeps its
/// panel, which shows the same settings). While it exists an offline match stands still: its constructor sets the game speed
/// to 0 and its destructor gives the kept speed back (<c>OptionsPanel::ctor</c> S 005e62f0, <c>dtor</c> S 005e61b0; not in a
/// network session); the remake stops the match as its pause does (<see cref="CurrentMatch.StopForOptions"/>), without the pause
/// panel. Closing writes the settings (S 005e5b70 and the destructor): the game writes <c>settings.xml</c> after any change.
/// </para>
/// <para>
/// Unattended: <c>core.game.options.change {control, index, value}</c> chooses entry <c>index</c> of a combo box or moves a slider
/// to <c>value</c> (0..1) by the control's name (<see cref="OriginalOptions.Names"/> or a remake element's), <c>.tab {name}</c>
/// clicks a tab's button (<c>.group {name}</c> the same, by a tab's or a group's name), <c>.close</c> is the close button,
/// <c>.hide</c> and <c>.toggle</c> are the game menu's:
/// </para>
/// <code><![CDATA[
/// --emit=engine.options?tab=audio;core.game.options.change?control=musicVol&value=0.5;core.game.options.tab?name=shadows;core.game.options.close
/// ]]></code>
/// </summary>
[Overlay("core.game.options", Replaces = EngineIds.Options)]
public sealed class OptionsOverlay : Overlay<OptionsParams>
{
    readonly OptionsScreen screen;
    readonly CurrentMatch match;
    readonly ModContext ctx;
    OptionsPanel? panel;

    public OptionsOverlay(OptionsScreen screen, CurrentMatch match, ModContext ctx)
    {
        this.screen = screen;
        this.match = match;
        this.ctx = ctx;
    }

    protected override object? Open(OptionsParams p)
    {
        var rc = new RenderContext(ctx);
        var ui = new UiBuilder(rc.Document(UiLayout.TemplatesFile), rc.Texture);
        var holder = new Control { Name = "Options", MouseFilter = Control.MouseFilterEnum.Ignore };
        holder.SetAnchorsPreset(Control.LayoutPreset.FullRect);
        var window = WindowSettings.Current;
        var display = window.Mode == WindowMode.Windowed ? (window.Width, window.Height)
            : (WindowSettings.ScreenSize(window.Screen).X, WindowSettings.ScreenSize(window.Screen).Y);
        var targets = new OptionTargets { DisplaySize = display, LobbyExists = false, Match = MatchSettingsOf(match.Host) };
        panel = new OptionsPanel(ui, rc.Document(OptionsPanel.LayoutFile), rc.Document(OptionsPanel.TabsLayoutFile), targets, ctx.Settings, Intents);
        holder.AddChild(panel);
        panel.FadedOut += Close;
        screen.Panel = panel;
        // OptionsPanel::ctor S 005e62f0: an offline game stands still while the panel exists
        match.StopForOptions();
        // a new panel: the tab at once (its tab control is loaded with the fade time 0, TabControl::LoadFromXml S 004bad00)
        if (p.Tab is { Length: > 0 } tab && !panel.ShowTab(tab, fade: false)) GD.PrintErr($"core.game.options: no tab {tab}");
        return holder;
    }

    // the running match's match settings, which the panel changes by the match's command; null outside a match. The panel is
    // opened between ticks (an offline match stands still under it), so the world's values are read here, on the main thread.
    // Who may send the command is the command's rule (SetMatchSetting). It is the host's decision about the session, not one of
    // the original's player commands, so it is not dropped while the session hangs (the panel stops an offline match, which
    // hangs after two seconds): it is submitted as the session's own (force), and offline it runs at once, between two ticks.
    static MatchSettingsLink? MatchSettingsOf(ISimHost? host) =>
        host?.World is { MatchSettings.Count: > 0 } world
            ? new MatchSettingsLink(name => world.MatchSettings.Has(name) ? world.MatchSettings.Value(name) : null,
                (name, value) => host.Submit(new SetMatchSetting(name, SettingValue.Format(value)), force: true).Queued)
            : null;

    protected override void Reopen(OptionsParams p)
    {
        if (panel is null) return;
        // shown again while it fades out: the fade turns round (FadeIn from the current opacity, S 004c3d50)
        if (!panel.Visible || panel.Modulate.A < 1) panel.FadeIn();
        if (p.Tab is { Length: > 0 } tab && !panel.ShowTab(tab)) GD.PrintErr($"core.game.options: no tab {tab}");
    }

    public override void Closed()
    {
        // the destructor S 005e61b0: the kept game speed back, the settings written
        match.ResumeAfterOptions();
        NetworkSettings.Current.NotifyChanged();
        if (screen.Panel == panel) screen.Panel = null;
        panel = null;
    }
}

/// <summary>
/// The tab the options panel shows (a tab's id, an alias of <see cref="EngineOptions.TabAliases"/>, a section's id or a group's
/// name).
/// </summary>
public sealed record OptionsParams(string? Tab = null);

/// <summary>
/// The open options panel (core.game's one object of the class), for the handlers and the game screen.
/// </summary>
public sealed class OptionsScreen
{
    public OptionsPanel? Panel { get; internal set; }
}

/// <summary>
/// The options panel's controls and the game menu's hide as intents.
/// </summary>
public sealed class OptionsHandlers
{
    readonly OptionsScreen screen;
    readonly IntentEmitter intents;

    public OptionsHandlers(OptionsScreen screen, IntentEmitter intents)
    {
        this.screen = screen;
        this.intents = intents;
    }

    /// <summary>
    /// A control changed as the player changes it.
    /// </summary>
    [Handler("core.game.options.change")]
    void Change(OptionsChangeParams p)
    {
        if (screen.Panel is not { } panel) return;
        if (!panel.Change(p.Control, p.Index, p.Value)) GD.PrintErr($"core.game.options.change: no control {p.Control}");
        else GD.Print($"core.game.options: {p.Control} changed (entry {p.Index}, value {p.Value})");
    }

    /// <summary>
    /// A click on a tab's button, by the tab's name.
    /// </summary>
    [Handler("core.game.options.tab")]
    void Tab(OptionsGroupParams p)
    {
        if (screen.Panel is { } panel && !panel.ShowTab(p.Name)) GD.PrintErr($"core.game.options.tab: no tab {p.Name}");
    }

    /// <summary>
    /// The tab that holds a group (by the group's or the tab's name), as a click on its button.
    /// </summary>
    [Handler("core.game.options.group")]
    void Group(OptionsGroupParams p) => Tab(p);

    /// <summary>
    /// The close button.
    /// </summary>
    [Handler("core.game.options.close")]
    void CloseButton() => screen.Panel?.Close();

    /// <summary>
    /// The game menu's hide (<c>SetOptionsPanelVisible(false)</c> S 005eac90): a linear fade out of a shown panel.
    /// </summary>
    [Handler("core.game.options.hide")]
    void Hide()
    {
        if (screen.Panel is { Shown: true } panel) panel.FadeOut(eased: false);
    }

    /// <summary>
    /// The game menu's <c>!Options</c> (<c>OnMenuComboSelected</c> S 005eb310 case 2): a shown panel hidden, else shown.
    /// </summary>
    [Handler("core.game.options.toggle")]
    void Toggle()
    {
        if (screen.Panel is { Shown: true } panel) panel.FadeOut(eased: false);
        else intents.Emit(EngineIds.Options);
    }
}

/// <summary>
/// A control by name and its new entry (combo box) or value 0..1 (slider).
/// </summary>
public sealed record OptionsChangeParams(string Control, int Index = 0, float Value = 0f);

/// <summary>
/// A tab's or a group's name.
/// </summary>
public sealed record OptionsGroupParams(string Name);
