using System.Runtime.CompilerServices;
using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The components on screen through a mod (docs/remake/mod-api.md §5.6; the test mod <c>tests/TestMods/PanelMod</c>): a
/// treasury on every player with a row of the mod's own kind, drawn by the kind its client part registers in core.game's
/// row kinds, and a button whose command names the player; a season on the world. core.game's patches put the components'
/// panels into the layout (the top bar's button, the player's panel, the world's in the quest log) and the slot into the
/// ship's, the flag's and the street's boxes. The mod unloads clean. (core.game's client entry needs a running Godot: the
/// mod's client part is loaded into its context and registered as its entry does.)
/// </summary>
public sealed class PanelModTests : IDisposable
{
    readonly ModTestKit kit = new();

    public void Dispose() => kit.Dispose();

    [Fact]
    public void APlayersTreasuryShowsInItsPanelWithTheModsOwnRowAndItsButtonActsForThePlayer()
    {
        if (!MatchKit.Available || MatchKit.Conversion is not { } conversion) return;
        var target = Path.Combine(kit.ModsFolder, "panelmod");
        Directory.CreateDirectory(Path.Combine(target, "bin"));
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", "PanelMod");
        File.Copy(Path.Combine(built, "mod.xml"), Path.Combine(target, "mod.xml"));
        File.Copy(Path.Combine(built, "bin", "PanelMod.dll"), Path.Combine(target, "bin", "PanelMod.dll"));
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        ComponentRows.Register(scope.For("core.game"));
        var set = Load(conversion);
        Play(set, scope);
        var result = set.Unload();
        Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
        Assert.DoesNotContain(scope.Get(ComponentRows.Registry).Entries, e => e.Owner == "panelmod");
        scope.RemoveOwner("core.game");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet Load(string conversion)
    {
        var catalog = ModCatalog.Scan(new[] { ModTestKit.CoreGame() }, kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "panelmod" });
        Assert.Empty(errors);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", Path.Combine(conversion, "data")));
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add }, order);
        Assert.False(set.Diagnostics.HasErrors, string.Join("\n", set.Diagnostics.Errors));
        return set;
    }

    // the client part into the mod's load context, its row kind registered as its entry does (core.game's client entry needs a
    // running Godot, so the test loads no client code through the mod set)
    [MethodImpl(MethodImplOptions.NoInlining)]
    static void RegisterClient(ModSet set)
    {
        var sim = set.Mods.Single(m => m.Id == "panelmod").Code.Single(a => a.GetName().Name == "PanelMod");
        var client = System.Runtime.Loader.AssemblyLoadContext.GetLoadContext(sim)!
            .LoadFromAssemblyPath(Path.Combine(AppContext.BaseDirectory, "testmods", "PanelMod.Client", "bin", "PanelMod.Client.dll"));
        client.GetType("PanelMod.Client.ClientEntry")!.GetMethod("Register", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)!
            .Invoke(null, [RegistrySet.Current.For("panelmod")]);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static void Play(ModSet set, RegistrySet scope)
    {
        RegisterClient(set);
        // core.game's patches: the panels' elements and the slot in the entity boxes the components now reach
        var layout = set.Documents!.Get("game/ui/layout/menuingame.xml")!.Root!;
        Assert.NotNull(layout.Element("btComponents"));
        Assert.Equal("componentSection", (string?)layout.Element("playerComponents")!.Element("ComponentSections")!.Attribute("template"));
        Assert.Equal("componentSection", (string?)layout.Element("questlog")!.Element("worldComponents")!.Element("ComponentSections")!.Attribute("template"));
        foreach (var box in new[] { "infoboxShip", "infoboxFlag", "infoboxStreet" })
            Assert.NotNull(layout.Element("selection")!.Element(box)!.Element("ComponentSections"));
        Assert.DoesNotContain(set.Documents.Problems.Texts(), t => t.Contains("component-panels", StringComparison.Ordinal));

        var map = MatchMaps.Load(MatchKit.Vfs, set.Registry, "MP_2P_steinfjord");
        var world = new World(set.Simulation!, MatchKit.WithoutComputers(map), new WorldInputs(set.Registry, map.Map));
        var host = MatchKit.Host(world);
        host.Step(60);
        // every player its treasury, the world its season
        var players = world.System<Core.Game.PlayerTable>().ActivePlayers.Select(p => p.Index).ToArray();
        Assert.Equal(2, players.Length);
        foreach (int p in players) Assert.NotNull(world.Components.Of(ComponentHolder.Player(p))?.Get("panelmod.treasury"));
        Assert.NotNull(world.Components.OfWorld?.Get("panelmod.season"));

        var panel = new ComponentPanelModel(ComponentHolder.Player(players[0]));
        panel.Update(null, world);
        Assert.True(panel.HasSections);
        panel.Open();
        panel.Update(null, world);
        var section = Assert.Single(panel.Sections);
        Assert.Equal(("panelmod.treasury", "Treasury"), (section.Component, section.Title));
        var rows = section.Rows.Select(r => r.GetType().Name).ToArray();
        Assert.Equal(new[] { "ComponentText", "ComponentBar", "ComponentGood", "ComponentStars", "ComponentButton" }, rows);
        Assert.Equal(6, ((ComponentBar)section.Rows[1]).Value);
        // the mod's row is drawn by the kind its client part registered, the base rows by core.game's
        var kinds = scope.Get(ComponentRows.Registry).Entries;
        var stars = ComponentRows.KindOf(kinds, section.Rows[3].GetType())!;
        Assert.Equal("StarsRow", stars.GetType().Name);
        Assert.Equal("panelmod", kinds.Single(e => ReferenceEquals(e.Value, stars)).Owner);
        Assert.Equal(typeof(ComponentBar), ComponentRows.KindOf(kinds, typeof(ComponentBar))!.Row);

        // the button's command for the player: the owner spends, another player is refused
        var spend = ComponentAction.Of(panel.Holder, section.Component, 1);
        Assert.Equal("not-owner", world.Execute(spend, players[1]).Reason);
        Assert.True(world.Execute(spend, players[0]).Accepted);
        panel.Update(null, world);
        Assert.Equal(0, ((ComponentBar)panel.Sections[0].Rows[1]).Value);
        panel.Close();

        var season = new ComponentPanelModel(ComponentHolder.World);
        season.Open();
        season.Update(null, world);
        Assert.Equal(("panelmod.season", "Season"), (Assert.Single(season.Sections).Component, season.Sections[0].Title));
        season.Close();
        scope.RemoveOwner("panelmod");
    }
}
