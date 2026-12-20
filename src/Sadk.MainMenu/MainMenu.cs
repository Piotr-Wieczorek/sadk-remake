using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Ui;

// at the start the main menu shows (other mods may route or replace this listener by its id)
[assembly: On("engine.start", Id = "core.mainmenu.boot", Emit = "core.mainmenu.main")]

namespace Core.MainMenu;

/// <summary>
/// core.mainmenu (docs/remake/mods.md §11a.4): the original's main menu (<c>nMenu::Main</c>, <c>menumain.xml</c>;
/// frontend-screens.md §3.2–§3.8) as a mode (<see cref="MainMenuView"/>), made entirely of what the mods declare through
/// intents: its panels (<c>core.mainmenu.addmenupanel</c>, <see cref="MenuPanel"/>) and their entries
/// (<c>core.mainmenu.addmenuitem</c>, <see cref="MenuItem"/>).
/// <para>
/// The menu's own panels and buttons are declared the same way, by listeners in core.mainmenu's <c>intents.xml</c> (free game
/// and load game by core.game's), so the original's menu is one set of entries that a mod extends, replaces (an entry of the
/// same id, or one naming the same layout button on the same panel) or takes away (by removing the listener that adds it, or
/// with <c>core.mainmenu.removemenuitem</c>). The layout gives the looks and the places: an entry that names a layout button
/// takes that button's element, the others are made from the layout's <c>mainmenubutton</c> template, and a panel stacks its
/// entries in the layout's rows by their order. What the original's <c>HandleButtonClicks</c> S 005e27c0 does per button
/// are handlers the entries emit: <c>core.mainmenu.panel</c> (<c>SwitchPanel</c> S 005df8b0), <c>core.mainmenu.back</c>
/// (<c>GoBackPanel</c> S 005dfc00), <c>core.mainmenu.credits</c>, <c>core.mainmenu.continue</c> (<c>ContinueLastSavegame</c>
/// S 005dfef0) and <c>core.mainmenu.exit</c>; a mission tile announces <see cref="CampaignMapChosen"/>, which core.game's
/// <c>intents.xml</c> turns into a match.
/// </para>
/// </summary>
public sealed class MainMenuMod : IClientMod
{
    readonly List<MenuItem> added = new();
    readonly List<MenuPanel> panels = new();
    ModContext? ctx;

    /// <summary>
    /// The entries in the order they were added (a replaced entry counts as added anew).
    /// </summary>
    public IReadOnlyList<MenuItem> Added => added;

    /// <summary>
    /// The entries in their order (lower first, then as added).
    /// </summary>
    public IReadOnlyList<MenuItem> Items => MainMenuRules.Ordered(added);

    /// <summary>
    /// The panels in the order they were declared.
    /// </summary>
    public IReadOnlyList<MenuPanel> Panels => panels;

    /// <summary>
    /// The panel of the id, or null.
    /// </summary>
    public MenuPanel? Panel(string id) => panels.FirstOrDefault(p => p.Id == id);

    /// <summary>
    /// The entries or the panels changed; an open menu shows them again.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// The open menu, while <c>core.mainmenu.main</c> is the mode.
    /// </summary>
    internal MainMenuView? View { get; set; }

    public void OnLoad(ModContext ctx)
    {
        this.ctx = ctx;
        // BtContinue is enabled only with a last save (S 005e1dfd)
        ctx.Register(MainMenuConditions.Registry, MainMenuConditions.LastSave, () => (ctx.Services.Get<UserProfile>() ?? UserProfile.Current).LastSaveName.Length > 0);
        RegisterEntries(ctx.Registrar);
    }

    /// <summary>
    /// core.mainmenu's entries of the open registries (mods.md §14.5) beside its condition: the main menu's widget kinds
    /// (<see cref="UiWidgetKinds"/>: its buttons and the campaign's scroller) and the campaign panel's controller
    /// (<see cref="MenuPanelControllers"/>). A tool or a test that loads no client mod set
    /// registers them so, for an owner of its choice.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static void RegisterEntries(Registrar to)
    {
        to.Register(UiWidgetKinds.Registry, MainMenuButton.Kind, () => new MainMenuButton());
        to.Register(UiWidgetKinds.Registry, MenuScroller.Kind, () => new MenuScroller());
        to.Register(MenuPanelControllers.Registry, MenuPanelControllers.Campaign, () => new CampaignPanelController());
    }

    /// <summary>
    /// Adds an entry, or replaces the entry of the same id (so a mod may add its entries at every start).
    /// </summary>
    [Handler("core.mainmenu.addmenuitem")]
    void AddMenuItem(MenuItem item)
    {
        added.RemoveAll(i => i.Id == item.Id);
        added.Add(item);
        Changed?.Invoke();
    }

    /// <summary>
    /// Takes the entry of the id away.
    /// </summary>
    [Handler("core.mainmenu.removemenuitem")]
    void RemoveMenuItem(MenuItemId item)
    {
        if (added.RemoveAll(i => i.Id == item.Id) > 0) Changed?.Invoke();
    }

    /// <summary>
    /// Declares a panel, or replaces the panel of the same id.
    /// </summary>
    [Handler("core.mainmenu.addmenupanel")]
    void AddMenuPanel(MenuPanel panel)
    {
        panels.RemoveAll(p => p.Id == panel.Id);
        panels.Add(panel);
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>SwitchPanel</c> S 005df8b0: the open menu shows the panel; without an open menu the menu opens on it.
    /// </summary>
    [Handler("core.mainmenu.panel")]
    void ShowPanel(MenuPanelId panel)
    {
        if (View is { } view) view.SwitchPanel(panel.Id);
        else ctx?.Intents.Emit(Intent.Of("core.mainmenu.main", ("panel", panel.Id)));
    }

    /// <summary>
    /// <c>GoBackPanel</c> S 005dfc00: the open menu shows the shown panel's <see cref="MenuPanel.Back"/>.
    /// </summary>
    [Handler("core.mainmenu.back")]
    void Back() => View?.GoBack();

    /// <summary>
    /// <c>BtCredits</c> (S 005e27c0 key 3): the open menu shows the credits.
    /// </summary>
    [Handler("core.mainmenu.credits")]
    void Credits() => View?.OpenCredits();

    /// <summary>
    /// <c>BtContinue</c> (S 005e27c0 key 8, <c>ContinueLastSavegame</c> S 005dfef0): the profile's last save loads, or the open
    /// menu says it is missing.
    /// </summary>
    [Handler("core.mainmenu.continue")]
    void Continue() => View?.ContinueLastSavegame();

    /// <summary>
    /// <c>BtExitGame</c> (S 005e27c0 key 4): the open menu asks whether to leave the game (the requester "exit to desktop",
    /// dialog slot 4), whose yes emits <c>engine.quit</c>.
    /// </summary>
    [Handler("core.mainmenu.exit")]
    void Exit() => View?.OpenExitRequester();
}

/// <summary>
/// An entry of the main menu (<c>core.mainmenu.addmenuitem</c>): a button on <c>Panel</c> that emits <c>Emit</c> (a mode,
/// an overlay or a handler) with <c>Params</c> (<c>name=value&amp;name=value</c>).
/// <para>
/// <c>Button</c> names a button of <c>menumain.xml</c> (<c>BtSinglePlayer</c>, <c>BtFreegame</c>, <c>CampaignBack0</c>, …)
/// whose element the entry takes: its look, its caption, its hover help and its hotkey; of the entries on one panel that name
/// the same button the one added last stands. Without one the button is made from the layout's <c>mainmenubutton</c>.
/// <c>Text</c> (a text key such as <c>!SINGLE PLAYER</c> is translated, other text is shown as it is), <c>Tip</c> (what the
/// hover help shows) and <c>Hotkey</c> (the layout's form: one character, or two digits for a key code, <c>27</c> Esc) replace
/// the layout button's when given. <c>Order</c> places the entry among its panel's (lower first; the menu's own are 100, 200,
/// … and its last button, "Exit" or "Back", 1000; an entry without one stands above that last button). <c>Enabled</c> names a
/// condition (<see cref="MainMenuConditions"/>) the button is enabled by; an entry without <c>Emit</c> is shown disabled.
/// </para>
/// </summary>
[ModApi]
public sealed record MenuItem(string Id, string? Text = null, string? Emit = null, string? Params = null, int Order = 900,
    string? Panel = null, string? Button = null, string? Tip = null, string? Hotkey = null, string? Enabled = null)
{
    /// <summary>
    /// The panel an entry without <c>Panel</c> stands on.
    /// </summary>
    public const string DefaultPanel = MainMenuRules.PanelMain;

    /// <summary>
    /// The panel the entry stands on.
    /// </summary>
    public string PanelId => Panel is { Length: > 0 } p ? p : DefaultPanel;

    /// <summary>
    /// The intent the entry emits, or null for none (the button is disabled).
    /// </summary>
    public Intent? Intent => Emit is { Length: > 0 } e ? Sadk.Engine.Intents.Intent.Parse(Params is { Length: > 0 } p ? $"{e}?{p}" : e) : null;
}

/// <summary>
/// A panel of the main menu (<c>core.mainmenu.addmenupanel</c>): the layout's element of the name <c>Id</c> under
/// <c>Banner</c> (<c>PanelMain</c>, <c>PanelSinglePlayer</c>, <c>PanelCampaign</c>), or a panel made as <c>PanelSinglePlayer</c>
/// is (a picture over the banner) for any other id. A layout panel that no declaration names is not built.
/// <para>
/// <c>Back</c> is the panel <c>core.mainmenu.back</c> shows from it (<c>GoBackPanel</c> S 005dfc00); <c>Preset</c> the lobby
/// camera preset that showing it cuts to, −1 for none (<c>SwitchPanel</c> S 005df8b0). With <c>Rows</c> the entries stand in
/// the layout's rows (the panel's own buttons' first row and spacing; <c>PanelMain</c>'s for a panel the layout lacks), in their
/// order, the last one's bottom above where the banner's element <c>Limit</c> starts to draw (its picture's first row that is
/// not fully transparent; the panel's bottom when the layout has no element of that name); entries that do not fit scroll in
/// the rows above the last one. Without it an entry stands where its layout
/// button stands (the campaign panel), and an entry without a layout button is not shown.
/// </para>
/// <para>
/// <c>Controller</c> names the panel's behaviour beyond its entries, an entry of <see cref="MenuPanelControllers.Registry"/>
/// (core.mainmenu declares <c>PanelCampaign</c> with <see cref="MenuPanelControllers.Campaign"/>); null for none.
/// </para>
/// </summary>
[ModApi]
public sealed record MenuPanel(string Id, string Back = MainMenuRules.PanelMain, int Preset = -1, string Limit = "LogoSettlers", bool Rows = true,
    string? Controller = null);

/// <summary>
/// The parameter of <c>core.mainmenu.removemenuitem</c>: the entry's id.
/// </summary>
public sealed record MenuItemId(string Id);

/// <summary>
/// The parameter of <c>core.mainmenu.panel</c>: the panel's id.
/// </summary>
public sealed record MenuPanelId(string Id);

/// <summary>
/// <c>core.mainmenu.campaignmap</c>: a mission tile was clicked (<c>StartCampaignMap</c> S 005df2c0): <c>Map</c> the map's file,
/// <c>Resources</c> the campaign difficulty, the highest marked difficulty button (2 when none is; the descriptor's
/// <c>+0x20</c>, which becomes every player's <c>+0xec</c>, the start resources: the panel's headline is
/// <c>!LOBBY_START_RESOURCES_LABEL</c>), <c>Campaign</c> and <c>Index</c> the campaign's name and the tile. core.game's
/// <c>intents.xml</c> starts the match on it; a mod replaces that listener by its id or adds one of its own.
/// </summary>
[ModApi]
[Event("core.mainmenu.campaignmap")]
public sealed record CampaignMapChosen(string Map, int Resources, string Campaign = "", int Index = -1);

/// <summary>
/// <c>core.mainmenu.main</c> (<c>nMenu::Main::Activate</c> S 005deee0): the menu built anew from its layout and the declared
/// entries at every activation, on the panel <c>panel</c> (<c>PanelMain</c> when not given, as <c>OnInitLoadXml</c> S 005e0bb0
/// switches to panel 0).
/// </summary>
[Mode("core.mainmenu.main")]
public sealed class MainMenuMode : Mode<MainMenuParams>
{
    readonly MainMenuMod mod;
    readonly ModContext ctx;
    MainMenuView? view;
    Sadk.Presentation.PresentationScope? scope;

    public MainMenuMode(MainMenuMod mod, ModContext ctx)
    {
        this.mod = mod;
        this.ctx = ctx;
    }

    protected override object? Enter(MainMenuParams p)
    {
        // the menu screen's scope of registries: what is registered for this screen goes when it leaves (mods.md §14.5)
        scope = Sadk.Presentation.PresentationCatalog.OpenScope(Sadk.Presentation.PresentationCatalog.Screen);
        view = new MainMenuView(mod, ctx, Intents, MainMenuRules.PanelId(p.Panel));
        mod.View = view;
        // nMenu::Main::Activate S 005deee0: the main theme (menu track 0 of the music document)
        Sadk.Presentation.Audio.AudioService.Current?.MenuMusic.Play("main");
        return view;
    }

    public override void Exit()
    {
        if (mod.View == view) mod.View = null;
        view?.Detach();
        view = null;
        scope?.Dispose();
        scope = null;
    }
}

/// <summary>
/// <c>core.mainmenu.main</c>'s parameters: the panel shown first, by its id (<c>PanelMain</c>, <c>PanelSinglePlayer</c>,
/// <c>PanelCampaign</c>, a mod's panel), or by the original's number of it (<c>activePanel</c>: 0, 1, 2).
/// </summary>
public sealed record MainMenuParams(string? Panel = null);

/// <summary>
/// The main menu's type variations, declared in core.mainmenu's <c>assets/ui/theme.tres</c> (merged into the UI theme,
/// <c>Sadk.Presentation.Ui.UiTheme</c>); a mod restyles the menu by changing them in its own <c>ui/theme.tres</c>.
/// </summary>
public static class MainMenuTheme
{
    /// <summary>
    /// <c>Panel</c>: the plain colour behind the menu, where the original shows its 3D world (<c>BG_3D</c>).
    /// </summary>
    public const string Background = "MainMenuBackground";

    /// <summary>
    /// <c>Label</c>: the build line in the corner.
    /// </summary>
    public const string Build = "MainMenuBuild";
}
