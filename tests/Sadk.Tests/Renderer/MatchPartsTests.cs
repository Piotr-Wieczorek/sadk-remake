using Core.Game.Rendering;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The match's parts (<see cref="MatchParts"/>): the base game's are registered entries under their names and orders
/// (<see cref="BaseMatchParts"/>) in the order the view installed them by hand before they were (the feeds, the effects, the
/// audio, the script's screens, the debug commands, the camera, the autosave, the quick save, the session, the build mode, the
/// settings panel, the HUD, the network info, the end of the game, then the map's day and weather after them); a mod's part
/// goes between two, replaces one or leaves it out, and its entries go with it. The installation itself needs a scene tree; a
/// match run shows it (its log's <c>closed:</c> line names the parts in the order they were undone).
/// </summary>
public sealed class MatchPartsTests
{
    internal static readonly (string Name, int Order)[] Base =
    {
        ("core.game.feeds", 100), ("core.game.effects", 110), ("core.game.audio", 200), ("core.game.scriptUi", 210),
        ("core.game.debugCommands", 300), ("core.game.camera", 310), ("core.game.autosave", 400), ("core.game.quickSave", 410),
        ("core.game.session", 420), ("core.game.build", 500), ("core.game.settings", 600), ("core.game.hud", 700),
        ("core.game.netInfo", 710), ("core.game.gameEnd", 720), ("core.game.environment", 800),
    };

    [Fact]
    public void TheBasePartsComeInTheirOrderAndAModsPartGoesBetweenReplacesOrLeavesOne()
    {
        using var scope = new RegistrySet("test");
        using var used = RegistrySet.Use(scope);
        BaseMatchParts.Register(scope.For("core.game"));
        var registry = scope.Get(MatchParts.Registry);
        Assert.Equal(Base, registry.Entries.Select(e => (e.Name, e.Order)));
        Assert.All(registry.Entries, e => Assert.Equal("core.game", e.Owner));
        Assert.All(registry.Entries, e => Assert.True(e.Order < MatchParts.DefaultOrder, $"{e.Name} is not in the base game's range"));

        var mod = scope.For("mymod");
        mod.Register(MatchParts.Registry, "mymod.between", _ => null, after: BaseMatchParts.Hud);
        mod.Register(MatchParts.Registry, "mymod.late", _ => null);
        Func<MatchContext, IDisposable?> none = _ => null;
        mod.Register(MatchParts.Registry, BaseMatchParts.QuickSave, none, BaseMatchParts.Order.QuickSave);
        var names = MatchParts.Registered;
        Assert.Equal("mymod.between", names[names.ToList().IndexOf(BaseMatchParts.Hud) + 1]);
        Assert.Equal(BaseMatchParts.NetInfo, names[names.ToList().IndexOf(BaseMatchParts.Hud) + 2]);
        Assert.Equal("mymod.late", names[^1]);
        Assert.Same(none, registry.Find(BaseMatchParts.QuickSave)!.Value);
        Assert.Equal("mymod", registry.Find(BaseMatchParts.QuickSave)!.Owner);

        // the mod gone: the base game's parts as they were
        scope.RemoveOwner("mymod");
        Assert.Equal(Base, registry.Entries.Select(e => (e.Name, e.Order)));
        Assert.Equal("core.game", registry.Find(BaseMatchParts.QuickSave)!.Owner);
    }
}
