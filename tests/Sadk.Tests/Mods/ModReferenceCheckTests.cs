using Mono.Cecil;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The reference check at a mod's load (<see cref="ModReferenceCheck"/>, mod-surface.md §3.1 P6): a built mod that references
/// a member or a type the running game does not have is refused when it loads, with an error naming the member and the game's
/// version, before any of its code runs; a mod whose references are all there loads as before. The stale mod is a test mod's
/// assembly with one reference renamed, as a mod built against an older version of the game is.
/// </summary>
public sealed class ModReferenceCheckTests : IDisposable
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

    static string Built(string assembly) => Path.Combine(AppContext.BaseDirectory, "testmods", assembly, "bin", assembly + ".dll");

    /// <summary>
    /// The test mod's assembly with one of its references into the engine renamed.
    /// </summary>
    static byte[] Stale(string assembly, Func<ModuleDefinition, bool> rename)
    {
        using var module = ModuleDefinition.ReadModule(new MemoryStream(File.ReadAllBytes(Built(assembly))));
        Assert.True(rename(module), "the test mod no longer makes the reference this test renames");
        var image = new MemoryStream();
        module.Write(image);
        return image.ToArray();
    }

    [Fact]
    public void ACurrentModsReferencesAreAllThere()
    {
        using var check = new ModReferenceCheck();
        foreach (var mod in new[] { "VikingsMod", "OldNamesMod", "RuleLayersMod" })
            Assert.Empty(check.Check(File.ReadAllBytes(Built(mod))).Missing);
    }

    [Fact]
    public void AMissingMemberAndAMissingTypeAreNamed()
    {
        using var check = new ModReferenceCheck();
        var member = check.Check(Stale("OldNamesMod", m =>
        {
            var reference = m.GetMemberReferences().FirstOrDefault(r => r.Name == "get_World" && r.DeclaringType.Name == "PlacementSite")
                            ?? m.GetMemberReferences().First(r => r.DeclaringType.Namespace.StartsWith("Sadk.Engine", StringComparison.Ordinal) && r.Name == ".ctor");
            reference.Name = reference.Name == ".ctor" ? "Gone" : "get_Gone";
            return true;
        }));
        var missing = Assert.Single(member.Missing);
        Assert.Matches(@"^Sadk\.Engine\.\S+\.(get_)?Gone\(.*\) \(Sadk\.\w+\)$", missing);

        var type = check.Check(Stale("OldNamesMod", m =>
        {
            var reference = m.GetTypeReferences().First(r => r.FullName == "Sadk.Engine.Simulation.IPlacementRule");
            reference.Name = "IGoneRule";
            return true;
        }));
        Assert.Contains("the type Sadk.Engine.Simulation.IGoneRule (Sadk.Engine)", type.Missing);
        // the type's members are not named a second time
        Assert.DoesNotContain(type.Missing, x => x.Contains("IGoneRule.", StringComparison.Ordinal));

        Assert.Equal($"bin/M.dll uses X.Y() (Sadk.Engine), which the game {EngineInfo.Version} does not have: the mod was built for another version " +
                     "(sdk/api/breaking.md names what changed); build it again for this one", ModReferenceCheck.Message("bin/M.dll", "X.Y() (Sadk.Engine)"));
    }

    [Fact]
    public void TheLoadRefusesAModBuiltForAnotherVersionAndRunsNoneOfItsCode()
    {
        using var vfs = new VirtualFileSystem();
        var dir = kit.CodeMod("oldnames", "OldNamesMod");
        File.WriteAllBytes(Path.Combine(dir, "bin", "OldNamesMod.dll"), Stale("OldNamesMod", m =>
        {
            // the entry point's interface method: IMod.OnLoad is implemented, so the reference is to the interface type; the
            // attribute constructor [GameRule(string)] is a member reference
            var ctor = m.GetMemberReferences().First(r => r.Name == ".ctor" && r.DeclaringType.Name == "GameRuleAttribute");
            ctor.DeclaringType.Name = "GameRuleOfOldAttribute";
            return true;
        }));
        var e = Assert.Throws<ModLoadException>(() => Load(vfs));
        var error = Assert.Single(e.Diagnostics.Errors);
        Assert.Equal("oldnames", error.Owner);
        Assert.Contains("bin/OldNamesMod.dll uses the type Sadk.Engine.Simulation.GameRuleOfOldAttribute (Sadk.Engine), which the game " + EngineInfo.Version + " does not have", error.Message);
    }
}
