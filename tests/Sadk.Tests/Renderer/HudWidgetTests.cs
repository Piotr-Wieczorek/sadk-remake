using System.Xml.Linq;
using Core.Game.Rendering.Hud;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Tests.Mods;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The HUD widgets by their layout elements (mods.md §14.3, <see cref="HudWidgets"/>): the base game's in the order
/// <c>Game::SetupHud</c> S 005ed700 attaches them, each for an element of the original's <c>menuingame.xml</c>; a mod's for
/// the element its patch adds (the test mod <c>tests/TestMods/HudMod</c>), gone again with the mod. The widgets' nodes need
/// a scene tree; a match run shows them.
/// </summary>
public sealed class HudWidgetTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    static readonly (string Element, int Order)[] Base =
    {
        ("selectionPicBG", 100), ("selectionPicture", 110), ("selectionBorder", 120), ("btBack", 130), ("btForward", 140),
        ("btSettings", 150), ("btTutorial", 160), ("miniMap", 200), ("miniMapBorder", 210), ("btInfoMap1", 220),
        ("btInfoMap2", 230), ("btInfoMap3", 240), ("btSpeed", 250), ("btOptions", 260), ("messages", 300),
        ("btStatistics", 310), ("goodInfoPanel", 320), ("cbMessages", 330), ("cbMenu", 340), ("sacrificetargetpanel", 350),
        ("sacrificePanel", 360), ("sacrificestartedeffect", 370), ("questlog", 400), ("btQuests", 410), ("questInfo", 420),
        ("chat", 430), ("tutorial", 440),
    };

    [Fact]
    public void TheBaseWidgetsComeInTheOrderOfSetupHudAndGoWithTheirRegistrations()
    {
        var registrations = BaseHudWidgets.Register();
        try
        {
            Assert.Equal(Base, HudWidgets.Registered);
            Assert.Equal(Base.Select(b => b.Element), HudWidgets.CreateAll().Select(w => w.Element));
            // a registration under a base name replaces that widget until it is disposed
            var replaced = HudWidgets.Register("btSpeed", 250, () => new HudButtonWidget("miniMapBorder", "mymod.speed"));
            Assert.IsType<HudButtonWidget>(HudWidgets.CreateAll().Single(w => w.Element == "btSpeed").Widget);
            replaced.Dispose();
            Assert.IsType<SpeedButtonWidget>(HudWidgets.CreateAll().Single(w => w.Element == "btSpeed").Widget);
        }
        finally
        {
            foreach (var r in registrations) r.Dispose();
        }
        Assert.Empty(HudWidgets.Registered);
    }

    [Fact]
    public void EveryBaseWidgetHasItsElementInTheOriginalsLayout()
    {
        if (MatchKit.Conversion is not { } c || !File.Exists(Path.Combine(c, "data", UiLayout.IngameFile))) return;
        var root = XDocument.Load(Path.Combine(c, "data", UiLayout.IngameFile)).Root!;
        foreach (var (element, _) in Base)
            Assert.True(root.Element(element) is not null || root.Descendants(element).Any(), $"menuingame.xml has no {element}");
    }

    [Fact]
    public void AModsPatchAddsAButtonWhoseWidgetItRegistersAndTakesAwayWithIt()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "game/ui/layout"));
        File.WriteAllText(Path.Combine(install, UiLayout.IngameFile), "<menuingame><miniMap/><miniMapBorder/></menuingame>");
        var dir = kit.Mod("hudmod", extra: "<Assemblies><Client>bin/HudMod.dll</Client></Assemblies>");
        var built = Path.Combine(AppContext.BaseDirectory, "testmods", "HudMod");
        Directory.CreateDirectory(Path.Combine(dir, "bin"));
        File.Copy(Path.Combine(built, "bin", "HudMod.dll"), Path.Combine(dir, "bin", "HudMod.dll"));
        kit.File(dir, "patches/menuingame.xml", File.ReadAllText(Path.Combine(built, "patches", "menuingame.xml")));
        var registrations = BaseHudWidgets.Register();
        try
        {
            var set = LoadAndCheck(install);
            var result = set.Unload();
            Assert.True(result.Clean, $"still loaded: {string.Join(", ", result.StillLoaded)}");
            Assert.Equal(Base, HudWidgets.Registered);
        }
        finally
        {
            foreach (var r in registrations) r.Dispose();
        }
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    ModSet LoadAndCheck(string install)
    {
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "hudmod" });
        Assert.Empty(errors);
        var set = ModSet.Load(new ModHost { Vfs = vfs, AssetLoaders = new AssetLoaders(), Log = kit.Log.Add, LoadClientCode = true }, order);
        Assert.DoesNotContain(kit.Log, l => l.Contains("error", StringComparison.OrdinalIgnoreCase));
        // the patched layout has the button, the registry its widget after the base game's (the mod's types stay in here, so
        // nothing on the test's stack keeps the mod loaded)
        var doc = set.Documents!.Get(UiLayout.IngameFile)!;
        Assert.Equal("bt_infomap1", doc.Root!.Element("hudmod.btHello")!.Attribute("template")!.Value);
        Assert.Equal(Base.Append(("hudmod.btHello", 1000)), HudWidgets.Registered);
        Assert.Equal("HudMod.HelloButton", HudWidgets.CreateAll()[^1].Widget.GetType().FullName);
        return set;
    }
}
