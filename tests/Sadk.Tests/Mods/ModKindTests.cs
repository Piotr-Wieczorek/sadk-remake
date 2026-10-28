using System.Runtime.CompilerServices;
using Sadk.Engine.Assets;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;

namespace Sadk.Tests.Mods;

/// <summary>
/// A registry kind of a mod's own (<see cref="Sadk.Engine.Registry.Registry.DefineKind{T}(string, string, bool)"/>): the test mod <c>tests/TestMods/TraitKindMod</c>
/// defines the kind <c>trait</c> with its own definition type and a first entry in its data stage; <c>TraitUserMod</c>, which
/// requires it, adds and changes entries of that kind in C# (looked up typed) and in its <c>defs/*.xml</c> (the element
/// named after the kind), one referring to another. The kind is a simulation kind: it enters the registry's checksum.
/// </summary>
[Collection("harmony")]
public sealed class ModKindTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    const string Xml = """
        <Defs>
          <Trait key="traituser.bold" parent="traitkind.brave" Opposite="traituser.timid"/>
          <Update kind="trait" key="traituser.timid" Strength="STRENGTH"/>
        </Defs>
        """;

    void Mods(int strength)
    {
        kit.CodeMod("traitkind", "TraitKindMod");
        var user = kit.CodeMod("traituser", "TraitUserMod", "<Dependencies><Requires id=\"traitkind\"/></Dependencies>");
        kit.File(user, "defs/traits.xml", Xml.Replace("STRENGTH", strength.ToString()));
    }

    ModSet Load(VirtualFileSystem vfs) => Load(kit, vfs);

    [MethodImpl(MethodImplOptions.NoInlining)]
    static ModSet Load(ModTestKit kit, VirtualFileSystem vfs)
    {
        var catalog = kit.Catalog();
        var (order, errors) = LoadOrder.Resolve(catalog, new[] { "traitkind", "traituser" });
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
    }

    static object? Member(Def d, string name) => d.GetType().GetProperty(name)!.GetValue(d);

    static string? Opposite(Def d) => ((Ref?)Member(d, "Opposite"))?.Entry?.Key;

    [Fact]
    public void AModsKindTakesEntriesOfAnotherModInCSharpAndXml()
    {
        Mods(7);
        using var vfs = new VirtualFileSystem();
        var set = LoadAndCheck(vfs);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndCheck(VirtualFileSystem vfs)
    {
        ModSet set;
        try { set = Load(vfs); }
        catch (ModLoadException x) { throw new Xunit.Sdk.XunitException(string.Join("\n", x.Errors.Texts().Concat(kit.Log))); }
        var r = set.Registry;
        var kind = r.Kind("trait");
        Assert.Equal("traitkind", kind.Owner);
        Assert.Equal("TraitDef", kind.DefinitionType.Name);
        Assert.False(kind.IsPresentation);
        Assert.Equal(new[] { "traitkind.brave", "traituser.timid", "traituser.bold" }, r.Entries("trait").Select(e => e.Key));
        Assert.Equal(new[] { "traitkind", "traituser", "traituser" }, r.Entries("trait").Select(e => e.Owner));
        var brave = r.Get("trait", "traitkind.brave").Definition;
        var timid = r.Get("trait", "traituser.timid").Definition;
        var bold = r.Get("trait", "traituser.bold").Definition;
        Assert.Equal(4, Member(brave, "Strength"));          // changed by the user mod's C# updates (looked up typed there)
        Assert.Equal(7, Member(timid, "Strength"));          // changed by its XML update
        Assert.Equal(1, Member(bold, "Strength"));           // copied from its parent in the definitions sub-stage
        Assert.Equal("traitkind.brave", Opposite(timid));    // C#: a reference by key, resolved at the freeze
        Assert.Equal("traituser.timid", Opposite(bold));     // XML: a reference to the other mod's entry of the kind
        Assert.Same(bold, r.Get<Def>("traituser.bold"));     // a typed lookup finds the mod's kind from the type
        Assert.True(r.TryGet<Def>("traitkind.brave", out var found) && found == brave);
        return set;
    }

    [Fact]
    public void TheKindsEntriesEnterTheRegistrysChecksum()
    {
        string Checksum(int strength)
        {
            using var k = new ModTestKit();
            k.CodeMod("traitkind", "TraitKindMod");
            var user = k.CodeMod("traituser", "TraitUserMod", "<Dependencies><Requires id=\"traitkind\"/></Dependencies>");
            k.File(user, "defs/traits.xml", Xml.Replace("STRENGTH", strength.ToString()));
            return LoadChecksum(k);
        }
        Assert.Equal(Checksum(7), Checksum(7));
        Assert.NotEqual(Checksum(7), Checksum(8));
    }

    static string LoadChecksum(ModTestKit k)
    {
        using var vfs = new VirtualFileSystem();
        var (set, checksum) = LoadAndRead(k, vfs);
        Assert.True(set.Unload().Clean);
        return checksum;
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    static (ModSet, string) LoadAndRead(ModTestKit k, VirtualFileSystem vfs)
    {
        var set = Load(k, vfs);
        return (set, set.Registry.Checksum);
    }
}
