using Godot;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;

// at the start the main menu shows (other mods may route or replace this listener by its id)
[assembly: On("engine.start", Id = "core.mainmenu.boot", Emit = "core.mainmenu.main")]

namespace Core.MainMenu;

/// <summary>
/// core.mainmenu (docs/remake/mods.md §11a): the original's main menu (<c>nMenu::Main</c>, <c>menumain.xml</c>; frontend-screens.md
/// §3.2–§3.8) as a mode (<see cref="MainMenuView"/>), and the entries mods add to it with <c>core.mainmenu.addmenuitem</c>.
/// <para>
/// An entry either takes over a button of the layout (<see cref="MenuItem.Button"/>: core.game's free game and load game take
/// <c>BtFreegame</c> and <c>BtLoad</c>, the menu's own settings and exit take <c>BtSettings</c> and <c>BtExitGame</c>), or
/// becomes a button of its own on <c>PanelMain</c>, made from the layout's <c>mainmenubutton</c> template like the original's
/// and placed above <c>BtExitGame</c> (the menu's own "Mods" entry, the tools' entries). A mod replaces what a layout button does
/// by adding an entry that names it.
/// </para>
/// </summary>
public sealed class MainMenuMod : IClientMod
{
    readonly List<MenuItem> items = new();

    /// <summary>
    /// The entries in their order (lower first, then as added).
    /// </summary>
    public IReadOnlyList<MenuItem> Items => items.Select((item, i) => (item, i)).OrderBy(x => x.item.Order).ThenBy(x => x.i).Select(x => x.item).ToList();

    /// <summary>
    /// The entries changed; an open menu shows them again.
    /// </summary>
    public event Action? Changed;

    /// <summary>
    /// <c>core.mainmenu.exit</c>: the open menu asks whether to leave the game (<c>BtExitGame</c>'s requester).
    /// </summary>
    public event Action? ExitRequested;

    public void OnLoad(ModContext ctx) => ctx.AddSettingsStage(new MainMenuSettings());

    /// <summary>
    /// Adds an entry, or replaces the entry of the same id (so a mod may add its entries at every start).
    /// </summary>
    [Handler("core.mainmenu.addmenuitem")]
    void AddMenuItem(MenuItem item)
    {
        items.RemoveAll(i => i.Id == item.Id);
        items.Add(item);
        Changed?.Invoke();
    }

    /// <summary>
    /// <c>HandleButtonClicks</c> S 005e27c0, key 4 (<c>BtExitGame</c>): the requester "exit to desktop" (dialog slot 4), whose yes
    /// emits <c>engine.quit</c>.
    /// </summary>
    [Handler("core.mainmenu.exit")]
    void Exit() => ExitRequested?.Invoke();

    /// <summary>
    /// The entry that takes over the layout button <paramref name="button"/> (the last added of that button), or null.
    /// </summary>
    public MenuItem? ItemFor(string button) => Items.LastOrDefault(i => i.Button == button);
}

/// <summary>
/// An entry of the main menu: its button shows <c>Text</c> (a text key such as <c>!SINGLE PLAYER</c> is translated, other
/// text is shown as it is) and emits <c>Emit</c> (a mode, an overlay or a handler) with <c>Params</c>
/// (<c>name=value&amp;name=value</c>); <c>Order</c> places the buttons of their own (the menu's own "Mods" is 900).
/// <c>Button</c> names a button of <c>menumain.xml</c> (<c>BtFreegame</c>, <c>BtSettings</c>, …) whose click the entry takes over;
/// its text is then the layout's. <c>Tip</c> is the text (key) the hover help shows for a button of its own.
/// </summary>
public sealed record MenuItem(string Id, string Text, string Emit, string? Params = null, int Order = 100, string? Button = null, string? Tip = null)
{
    /// <summary>
    /// The intent the entry emits.
    /// </summary>
    public Intent Intent => Intent.Parse(Params is { Length: > 0 } p ? $"{Emit}?{p}" : Emit);
}

/// <summary>
/// <c>core.mainmenu.main</c> (<c>nMenu::Main::Activate</c> S 005deee0): the menu built anew from its layout at every activation,
/// on the panel <c>panel</c> (0 when not given, as <c>OnInitLoadXml</c> S 005e0bb0 switches to panel 0).
/// </summary>
[Mode("core.mainmenu.main")]
public sealed class MainMenuMode : Mode<MainMenuParams>
{
    readonly MainMenuMod mod;
    readonly ModContext ctx;
    MainMenuView? view;

    public MainMenuMode(MainMenuMod mod, ModContext ctx)
    {
        this.mod = mod;
        this.ctx = ctx;
    }

    protected override object? Enter(MainMenuParams p)
    {
        int panel = p.Panel is MainMenuRules.NoPanel or < 0 or > MainMenuRules.PanelMods ? MainMenuRules.PanelMain : p.Panel;
        view = new MainMenuView(mod, ctx, Intents, panel);
        // nMenu::Main::Activate S 005deee0: the main theme (menu track 0 of the music document)
        Sadk.Presentation.Audio.AudioService.Current?.MenuMusic.Play("main");
        return view;
    }

    public override void Exit()
    {
        view?.Detach();
        view = null;
    }
}

/// <summary>
/// <c>core.mainmenu.main</c>'s parameters: the panel shown first (0 <c>PanelMain</c>, 1 <c>PanelSinglePlayer</c>, 2
/// <c>PanelCampaign</c>, 4 the remake's <c>PanelMods</c>).
/// </summary>
public sealed record MainMenuParams(int Panel = MainMenuRules.PanelMain);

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
