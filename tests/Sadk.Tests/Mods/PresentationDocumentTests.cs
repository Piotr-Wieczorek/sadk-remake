using System.Xml.Linq;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

public sealed class PresentationDocumentTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    [Fact]
    public void LayersMergeByKeyThenPatchesApplyInLoadOrder()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "game/settings"));
        File.WriteAllText(Path.Combine(install, "game/settings/buildings.xml"),
            "<Buildings><Building name=\"bakery\" size=\"small\"/><Building name=\"mill\" size=\"medium\"/></Buildings>");
        var a = kit.Mod("a");
        kit.File(a, "assets/game/settings/buildings.xml", "<Buildings><Building name=\"mill\" size=\"large\"/><Building name=\"brewery\"/></Buildings>");
        kit.File(a, "patches/10-bakery.xml", """
            <Patches>
              <Patch file="game/settings/buildings.xml">
                <SetAttribute xpath="//Building[@name='bakery']" name="size" value="medium"/>
                <Insert xpath="//Building[@name='bakery']" position="before"><Building name="well"/></Insert>
                <Remove xpath="//Building[@name='nothing']" optional="true"/>
              </Patch>
            </Patches>
            """);
        var b = kit.Mod("b", extra: "<Dependencies><Requires id=\"a\"/></Dependencies>");
        kit.File(b, "patches/x.xml", """
            <Patch file="game/settings/buildings.xml">
              <Add xpath="/Buildings"><Building name="yeastvat"/></Add>
              <Replace xpath="//Building[@name='brewery']"><Building name="brewery" yeast="1"/></Replace>
            </Patch>
            """);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "b", "a" });
        Assert.Empty(errors);
        var set = ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
        var doc = set.Documents!.Get("game/settings/buildings.xml")!;
        Assert.Equal(new[] { "well:", "bakery:medium", "mill:large", "brewery:", "yeastvat:" },
            doc.Root!.Elements().Select(e => $"{e.Attribute("name")!.Value}:{e.Attribute("size")?.Value}"));
        Assert.Equal("1", doc.Root.Elements().Single(e => (string?)e.Attribute("name") == "brewery").Attribute("yeast")!.Value);
        Assert.DoesNotContain(kit.Log, l => l.Contains("nothing']") && l.Contains("matches nothing"));
        set.Unload();
    }

    /// <summary>
    /// A patch that matches nothing (not optional) is an error of the load, not of the first screen that asks for the document.
    /// </summary>
    [Fact]
    public void APatchThatMatchesNothingFailsTheLoad()
    {
        var install = Path.Combine(kit.Root, "install");
        Directory.CreateDirectory(Path.Combine(install, "game/settings"));
        File.WriteAllText(Path.Combine(install, "game/settings/buildings.xml"), "<Buildings><Building name=\"bakery\"/></Buildings>");
        var a = kit.Mod("a");
        kit.File(a, "patches/10-bakery.xml", """
            <Patch file="game/settings/buildings.xml">
              <Remove xpath="//Building[@name='missing']"/>
            </Patch>
            """);
        var vfs = new VirtualFileSystem();
        vfs.Mount(new DirectoryLayer("install", install));
        var (order, errors) = LoadOrder.Resolve(kit.Catalog(), new[] { "a" });
        Assert.Empty(errors);
        var e = Assert.Throws<ModLoadException>(() => ModSet.Load(kit.Host(vfs, new AssetLoaders()), order));
        Assert.Contains(e.Diagnostics.Errors, d => d.ToString().Contains("[a]") && d.ToString().Contains("missing") && d.ToString().Contains("matches nothing"));
    }
}
