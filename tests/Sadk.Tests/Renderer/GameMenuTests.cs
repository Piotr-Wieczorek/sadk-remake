using Core.Game.Rendering.Hud;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The in-game menu <c>cbMenu</c> from its registry (<see cref="GameMenu"/>): the entries offered, their order, texts, intents and
/// whether they can be chosen, in the three roles (offline, the host of a network match, a guest), as the menu offered them
/// before it was a registry (<c>Game::LoadFromXml</c> S 005ecaf0, <c>Game::OnMenuComboSelected</c> S 005eb310, the remake's
/// <c>!Load</c> for the host); and a mod's entry between two base ones, a replaced entry, one left out.
/// </summary>
public sealed class GameMenuTests
{
    // the layout's strings of cbMenu (menuingame.xml string0..4)
    static readonly string[] Layout = ["!Save", "!Load", "!Options", "!Main Menu", "!Quit"];

    static string Dump(Registry<GameMenuEntry> menu, GameMenuState state) =>
        string.Join("; ", GameMenu.Offered(menu, Layout, state).Select(i => $"{i.Text} {i.Intent}{(i.Enabled ? "" : " disabled")}"));

    [Fact]
    public void TheBaseMenuOffersTheOriginalsEntriesInEachRole()
    {
        using var scope = new RegistrySet("test");
        GameMenu.Register(scope.For("core.game"));
        var menu = scope.Get(GameMenu.Registry);
        const string all = "!Save core.game.gamemenu.save; !Load core.game.gamemenu.load; !Options core.game.gamemenu.options; "
            + "!Main Menu core.game.gamemenu.mainmenu; !Quit core.game.gamemenu.quit";
        Assert.Equal(all, Dump(menu, new GameMenuState(Offline: true, HostsNetworkMatch: false)));
        Assert.Equal(all, Dump(menu, new GameMenuState(Offline: false, HostsNetworkMatch: true)));
        Assert.Equal("!Save core.game.gamemenu.save; !Options core.game.gamemenu.options; !Main Menu core.game.gamemenu.mainmenu; "
            + "!Quit core.game.gamemenu.quit", Dump(menu, new GameMenuState(Offline: false, HostsNetworkMatch: false)));
        Assert.Equal(new[] { GameMenu.Save, GameMenu.Load, GameMenu.Options, GameMenu.MainMenu, GameMenu.Quit },
            menu.Entries.Select(e => e.Name));
    }

    [Fact]
    public void AModsEntryGoesBetweenReplacesOrLeavesOneOut()
    {
        using var scope = new RegistrySet("test");
        GameMenu.Register(scope.For("core.game"));
        var menu = scope.Get(GameMenu.Registry);
        var mod = scope.For("mymod");
        var offline = new GameMenuState(true, false);
        using (mod.Register(GameMenu.Registry, "mymod.report",
                   new GameMenuEntry("mymod.report") { Text = "!mymod.report", EnabledWhen = s => !s.Offline }, GameMenu.Order.Options + 50))
        using (mod.Register(GameMenu.Registry, GameMenu.Quit, new GameMenuEntry(GameMenu.Quit) { LayoutString = 4, OfferedWhen = _ => false }, GameMenu.Order.Quit))
        using (mod.Register(GameMenu.Registry, GameMenu.Save, new GameMenuEntry("mymod.save") { Text = "!mymod.save" }, GameMenu.Order.Save))
        {
            Assert.Equal("!mymod.save mymod.save; !Load core.game.gamemenu.load; !Options core.game.gamemenu.options; "
                + "!mymod.report mymod.report disabled; !Main Menu core.game.gamemenu.mainmenu", Dump(menu, offline));
        }
        Assert.Equal(5, GameMenu.Offered(menu, Layout, offline).Count);
    }
}
