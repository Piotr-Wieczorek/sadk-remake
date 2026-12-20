using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.Game.Rendering.Hud;

/// <summary>
/// An entry of the in-game menu <c>cbMenu</c> (<see cref="GameMenu.Registry"/>): what it says, the intent a click emits, and
/// when it is offered and when it can be chosen.
/// </summary>
/// <param name="Intent">the intent a click emits (<c>id</c> or <c>id?name=value&amp;…</c>)</param>
[ModApi(Since = "0.4")]
public sealed record GameMenuEntry(string Intent)
{
    /// <summary>
    /// The entry's text (a text key); null: the layout's string <c>string&lt;n&gt;</c> of <c>cbMenu</c> at
    /// <see cref="LayoutString"/>.
    /// </summary>
    public string? Text { get; init; }

    /// <summary>
    /// The index <c>n</c> of the layout's <c>string&lt;n&gt;</c> the entry takes its text from when it has none of its own (the
    /// original's user value of the entry, <c>Game::OnMenuComboSelected</c> S 005eb310).
    /// </summary>
    public int? LayoutString { get; init; }

    /// <summary>
    /// Whether the menu offers the entry (null: always); asked when the HUD is built and when this machine's part in a network
    /// match changes.
    /// </summary>
    public Func<GameMenuState, bool>? OfferedWhen { get; init; }

    /// <summary>
    /// Whether the entry can be chosen (null: always); one that cannot is drawn greyed and ignores its clicks. Asked as
    /// <see cref="OfferedWhen"/> is.
    /// </summary>
    public Func<GameMenuState, bool>? EnabledWhen { get; init; }
}

/// <summary>
/// What a menu entry's conditions read (<see cref="GameMenuEntry.OfferedWhen"/>): whether the match is offline, whether this
/// machine hosts the network match, and the match (null in a tool or a test).
/// </summary>
[ModApi(Since = "0.4")]
public sealed record GameMenuState(bool Offline, bool HostsNetworkMatch, MatchContext? Match = null);

/// <summary>
/// One entry of the menu as it is offered: its name, its text key and whether it can be chosen.
/// </summary>
[ModApi(Since = "0.4")]
public readonly record struct GameMenuItem(string Name, string Text, bool Enabled, string Intent);

/// <summary>
/// The in-game menu <c>cbMenu</c>'s entries (ingame-ui.md §3.8.8, <c>Game::LoadFromXml</c> S 005ecaf0 and
/// <c>Game::OnMenuComboSelected</c> S 005eb310): a registry by name, each entry emitting an intent, listed in order. The base
/// game's are the original's five, under the texts of the layout's <c>string0..4</c> (their user values): <c>!Save</c>,
/// <c>!Load</c> (offered offline and to the host of a network match), <c>!Options</c>, <c>!Main Menu</c>, <c>!Quit</c>, their
/// intents handled by core.game (<see cref="HudHandlers"/>). A mod adds an entry, replaces one by its name or leaves it out
/// (an entry under its name that is never offered):
/// <code><![CDATA[
/// ctx.Register(GameMenu.Registry, "mymod.report", new GameMenuEntry("mymod.report") { Text = "!mymod.report" }, order: 350);
/// ctx.Register(GameMenu.Registry, GameMenu.Quit, new GameMenuEntry(GameMenu.Quit) { LayoutString = 4, OfferedWhen = _ => false },
///     GameMenu.Order.Quit);
/// ]]></code>
/// A replacement gives its order (else it goes to 1000, after the base entries). A HUD built before a registration does not get
/// the entry.
/// <para>
/// The original keeps !Save and !Load out of the menu outside the offline role (their action numbers stay). The remake keeps
/// !Save (each player's game writes its own copy, docs/remake/multiplayer.md §9) and !Load for the host of a network match, who
/// loads a save into the running match.
/// </para>
/// </summary>
[ModApi(Since = "0.4")]
public static class GameMenu
{
    /// <summary>
    /// The menu's entries by name, in their orders (the base game's 100..500, <see cref="Order"/>; a mod's at 1000 when it gives
    /// no order).
    /// </summary>
    public static readonly RegistryKey<GameMenuEntry> Registry = new("core.game.gameMenu") { DefaultOrder = 1000 };

    /// <summary>The base game's entries (and the intents they emit).</summary>
    public const string Save = "core.game.gamemenu.save", Load = "core.game.gamemenu.load", Options = "core.game.gamemenu.options",
        MainMenu = "core.game.gamemenu.mainmenu", Quit = "core.game.gamemenu.quit";

    /// <summary>
    /// The base game's entries' orders.
    /// </summary>
    public static class Order
    {
        public const int Save = 100, Load = 200, Options = 300, MainMenu = 400, Quit = 500;
    }

    /// <summary>
    /// Registers the base game's entries (core.game's client entry).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register(Registry, Save, new GameMenuEntry(Save) { LayoutString = 0 }, Order.Save);
        to.Register(Registry, Load, new GameMenuEntry(Load) { LayoutString = 1, OfferedWhen = s => s.Offline || s.HostsNetworkMatch }, Order.Load);
        to.Register(Registry, Options, new GameMenuEntry(Options) { LayoutString = 2 }, Order.Options);
        to.Register(Registry, MainMenu, new GameMenuEntry(MainMenu) { LayoutString = 3 }, Order.MainMenu);
        to.Register(Registry, Quit, new GameMenuEntry(Quit) { LayoutString = 4 }, Order.Quit);
    }

    /// <summary>
    /// The entries offered in <paramref name="state"/>, in order, each with its text (its own, else the layout's string; an
    /// entry with neither is left out) and whether it can be chosen.
    /// </summary>
    /// <param name="registry">the menu's registry</param>
    /// <param name="layout">the layout's strings <c>string0..</c> of <c>cbMenu</c></param>
    /// <param name="state">the match's state the conditions read</param>
    public static IReadOnlyList<GameMenuItem> Offered(Registry<GameMenuEntry> registry, IReadOnlyList<string> layout, GameMenuState state)
    {
        var items = new List<GameMenuItem>();
        foreach (var e in registry.Entries)
        {
            var entry = e.Value;
            if (entry.OfferedWhen is { } offered && !offered(state)) continue;
            var text = entry.Text ?? (entry.LayoutString is int n && n >= 0 && n < layout.Count ? layout[n] : null);
            if (text is null) continue;
            items.Add(new GameMenuItem(e.Name, text, entry.EnabledWhen?.Invoke(state) ?? true, entry.Intent));
        }
        return items;
    }
}
