using Sadk.Engine;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Mods;

/// <summary>
/// The slots' deprecated attribute names (<see cref="DeprecatedNames"/>, decision 1 of the mod API review): a mod written
/// with <c>[GameRule]</c>, <c>[Rule]</c>, <c>[NamedContract]</c>, <c>[Named]</c> and a derived attribute (the test mod
/// tests/TestMods/OldNamesMod) loads and runs as one in the new spelling does; the mod set names it with the names it uses,
/// the load logs it, and the start's message lists it by title, in every language of the engine's texts.
/// </summary>
public sealed class DeprecatedNamesTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    ModSet Load(VirtualFileSystem vfs)
    {
        var catalog = ModCatalog.Scan(Array.Empty<ModSource>(), kit.ModsFolder, Array.Empty<string>());
        var (order, errors) = LoadOrder.Resolve(catalog, catalog.Mods.Select(m => m.Id).ToArray());
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
    }

    [Fact]
    public void AModOfTheOldNamesLoadsRunsAndIsNamed()
    {
        using var vfs = new VirtualFileSystem();
        var mod0 = kit.CodeMod("oldnames", "OldNamesMod");
        File.WriteAllText(Path.Combine(mod0, "mod.xml"), File.ReadAllText(Path.Combine(mod0, "mod.xml")).Replace("<Title>oldnames</Title>", "<Title>Old names</Title>"));
        kit.CodeMod("vikings", "VikingsMod");
        var set = Load(vfs);
        Check(set);
        Assert.True(set.Unload().Clean);
    }

    // in a method of its own: what it reads of the mod's code is out of reach when the set is unloaded
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    void Check(ModSet set)
    {
        // the rule and its layer, declared and implemented under the old names
        var rule = set.Simulation!.Rules.Find("oldnames.answer")!;
        Assert.Equal(new[] { "oldnames:OldNames.OldAnswer", "oldnames:OldNames.OldAnswerTwice" }, rule.Layers.Select(l => l.ToString()));
        Assert.Equal(42, (int)rule.Contract.GetMethod("Answer")!.Invoke(rule.Implementation, null)!);
        // the pieces: one under the old name, one in the new spelling in the same old-named registry, one under a derived
        // attribute in the engine's registry
        var named = set.Simulation.Named;
        Assert.True(named.Contains("oldnames.greeting", "oldnames.hello"));
        Assert.True(named.Contains("oldnames.greeting", "oldnames.goodDay"));
        Assert.True(named.TryGet<IPlacementRule>(PlacementRules.Registry, "oldnames.anywhere", out _));

        // the set names the mod and the names it writes; a mod of the new spelling (vikings) is not named
        var mod = Assert.Single(set.Deprecations.Mods);
        Assert.Equal(("oldnames", "Old names"), (mod.Id, mod.Title));
        Assert.Equal(new[] { "GameRule", "Named", "NamedContract", "PlacementRule", "Rule" }, mod.Names);
        // the load logged it (what a headless run prints)
        Assert.Contains(kit.Log, l => l.StartsWith("mods: warning: oldnames uses deprecated attribute names ([GameRule], [Named], [NamedContract], [PlacementRule], [Rule])"));
        Assert.DoesNotContain(kit.Log, l => l.Contains("vikings uses deprecated"));
    }

    [Fact]
    public void AModSetOfTheNewSpellingNamesNone()
    {
        using var vfs = new VirtualFileSystem();
        kit.CodeMod("vikings", "VikingsMod");
        var set = Load(vfs);
        Assert.Empty(set.Deprecations.Mods);
        Assert.True(set.Unload().Clean);
    }

    // the start's message: the text key's {0} becomes the mods' titles, one per line; the key is in every language of the
    // engine's own texts (the start shows it as it shows enabled mods that are not installed)
    [Fact]
    public void TheStartsMessageListsTheModsByTitleInEveryLanguage()
    {
        var names = new DeprecatedNames(new[]
        {
            new DeprecatedMod("a", "Mod A", new[] { "Rule" }), new DeprecatedMod("b", "Mod B", new[] { "Named", "WorkBehaviour" }),
        });
        Assert.Equal("Mod A\nMod B", names.Titles);
        Assert.Equal("b uses deprecated attribute names ([Named], [WorkBehaviour]): it runs in this version and will not work in a future one ([Slot] and [SlotImplementation] replace them)",
            names.LogLines().Last());

        var dir = AppContext.BaseDirectory;
        while (dir is not null && !Directory.Exists(Path.Combine(dir, "src", "Sadk.Presentation", "assets"))) dir = Path.GetDirectoryName(dir);
        var languages = Directory.GetDirectories(Path.Combine(dir!, "src", "Sadk.Presentation", "assets", "game", "language"));
        Assert.True(languages.Length >= 2);
        foreach (var language in languages)
        {
            var lines = File.ReadAllLines(Path.Combine(language, "engine.txt"));
            Assert.Contains(lines, l => l.StartsWith(DeprecatedNames.TextKey + "\t") && l.Contains("{0}"));
        }
    }
}
