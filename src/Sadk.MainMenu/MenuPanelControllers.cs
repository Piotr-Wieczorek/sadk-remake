using Godot;
using Sadk.Engine;
using Sadk.Engine.Intents;
using Sadk.Engine.Mods;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Ui;

namespace Core.MainMenu;

/// <summary>
/// The behaviour of a main menu panel beyond its entries (a panel's <see cref="MenuPanel.Controller"/> names it): the campaign
/// panel's tiles, difficulty buttons and mission box are core.mainmenu's (<see cref="MenuPanelControllers.Campaign"/>), and a
/// mod's panel gets one the same way. The menu makes the controller anew at every build of the menu
/// (<see cref="MenuPanelControllers.Registry"/>), so it keeps no state across builds.
/// </summary>
[ModApi(Since = "0.4")]
public interface IMenuPanelController
{
    /// <summary>
    /// The menu was built: the panel's node and the layout's other parts stand.
    /// </summary>
    void Build(MenuPanelContext panel);

    /// <summary>
    /// The menu shows the panel (<c>SwitchPanel</c> S 005df8b0), fading over <paramref name="seconds"/> (0 without a fade).
    /// </summary>
    void Enter(float seconds) { }

    /// <summary>
    /// The menu shows another panel instead of this one.
    /// </summary>
    void Leave(float seconds) { }

    /// <summary>
    /// Every frame while the panel is shown and no requester is open (<c>Update</c> S 005e3810).
    /// </summary>
    void Update() { }

    /// <summary>
    /// The hover help the panel shows before its entries' (a caption and a description, <c>UpdateButtonDescription</c>
    /// S 005dfc40), null for none.
    /// </summary>
    (string Caption, string Description)? Help() => null;

    /// <summary>
    /// Buttons of the panel besides its entries whose <c>hotkey</c> the menu handles.
    /// </summary>
    IEnumerable<MainMenuButton> Buttons => [];
}

/// <summary>
/// What a panel's controller is given at the menu's build.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class MenuPanelContext
{
    /// <summary>
    /// The panel's id (<see cref="MenuPanel.Id"/>).
    /// </summary>
    public required string Id { get; init; }

    /// <summary>
    /// The menu's screen (the root the layout's parts stand under).
    /// </summary>
    public required Control View { get; init; }

    // the menu itself, for core.mainmenu's own controllers (the world flag, the credits)
    internal MainMenuView? Menu { get; init; }

    /// <summary>
    /// The layout's parts beside the banner the menu built (<c>Background</c>, <c>blackarea</c>, <c>legalLines</c>,
    /// <c>CampaignDesc</c>, <c>ButtonDesc</c>, <c>Banner</c>), by name.
    /// </summary>
    public required IReadOnlyDictionary<string, Control> Parts { get; init; }

    /// <summary>
    /// The part of the name (<see cref="Parts"/>), or null.
    /// </summary>
    public Control? Part(string name) => Parts.GetValueOrDefault(name);

    /// <summary>
    /// The panel's node under the banner.
    /// </summary>
    public required Control Node { get; init; }

    /// <summary>
    /// The layout's root (<c>menumain.xml</c> as the menu built it: its attributes, its parts beside the banner).
    /// </summary>
    public required UiElement Root { get; init; }

    /// <summary>
    /// The panel's element of the layout (<c>Banner/&lt;Id&gt;</c>; not there for a panel the layout lacks).
    /// </summary>
    public required UiElement Element { get; init; }

    /// <summary>
    /// The menu's builder (its templates, its textures, its intents).
    /// </summary>
    public required UiBuilder Ui { get; init; }

    /// <summary>
    /// The menu's documents and textures.
    /// </summary>
    public required RenderContext Render { get; init; }

    /// <summary>
    /// What the panel emits through (core.mainmenu's emitter).
    /// </summary>
    public required IntentEmitter Intents { get; init; }

    /// <summary>
    /// The player's profile (the set's service).
    /// </summary>
    public required UserProfile Profile { get; init; }
}

/// <summary>
/// The main menu's panel controllers by name (<c>core.mainmenu.panelControllers</c>): a panel declares the one it takes
/// (<c>&lt;Set name="controller" value="…"/&gt;</c> of <c>core.mainmenu.addmenupanel</c>); a mod registers one of its own, or
/// replaces core.mainmenu's under its name.
/// <code><![CDATA[
/// ctx.Register(MenuPanelControllers.Registry, "mymod.gallery", () => new GalleryController());
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class MenuPanelControllers
{
    /// <summary>
    /// The controllers' factories by name.
    /// </summary>
    public static readonly RegistryKey<Func<IMenuPanelController>> Registry = new("core.mainmenu.panelControllers");

    /// <summary>
    /// The campaign panel's controller (<see cref="CampaignPanelController"/>).
    /// </summary>
    public const string Campaign = "core.mainmenu.campaign";

    /// <summary>
    /// A new controller of the name in the current scope; null when none is registered under it.
    /// </summary>
    public static IMenuPanelController? Make(string? name) =>
        name is { Length: > 0 } && Registry.Current.TryGet(name, out var make) ? make() : null;
}
