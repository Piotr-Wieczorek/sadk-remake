using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.Registry;

using Registry = Sadk.Engine.Registry.Registry;
using ThingDef = RegistryTests.ThingDef;

/// <summary>
/// The ids of entries a mod defines without an original one (mods.md §6.4): assigned at the freeze from the key, with the
/// scheme of a mod command's wire id; a clash or −1 is a load error naming both entries; the original's ids stay.
/// </summary>
public sealed class RegistryIdTests
{
    static Registry NewRegistry()
    {
        var r = new Registry();
        r.DefineKind<ThingDef>("thing", "base", orderedByOriginalId: true);
        r.DefineKind<ThingDef>("other", "base");
        return r;
    }

    [Fact]
    public void AModEntryGetsTheHashOfItsKeyAtTheFreeze()
    {
        var r = NewRegistry();
        var original = r.Define("thing", "brauhaus", new ThingDef(), "base", originalId: unchecked((int)0xb0d378a3));
        var mod = r.Define("thing", "mod-x.brew", new ThingDef(), "mod-x");
        Assert.Throws<InvalidOperationException>(() => mod.Id);
        r.Freeze();

        Assert.Equal(unchecked((int)CommandType.HashWireId("mod-x.brew")), mod.Id);
        Assert.Equal(unchecked((int)0xe1a77cac), mod.Id);
        Assert.Null(mod.OriginalId);
        Assert.Same(mod, r.GetById("thing", mod.Id));
        Assert.Equal(unchecked((int)0xb0d378a3), original.Id);
        Assert.Equal(original.OriginalId, original.Id);
    }

    [Fact]
    public void TheIdDoesNotDependOnTheDefinitionOrder()
    {
        int IdIn(params string[] keys)
        {
            var r = NewRegistry();
            foreach (var k in keys) r.Define("thing", k, new ThingDef(), "mod-x");
            r.Freeze();
            return r.Get("thing", "mod-x.brew").Id;
        }
        Assert.Equal(IdIn("mod-x.brew", "mod-x.malt"), IdIn("mod-x.malt", "mod-x.brew"));
    }

    [Fact]
    public void AClashWithAnOriginalIdIsAnErrorNamingBoth()
    {
        var r = NewRegistry();
        r.Define("thing", "brauhaus", new ThingDef(), "base", originalId: Registry.IdFromKey("mod-x.brew"));
        r.Define("thing", "mod-x.brew", new ThingDef(), "mod-x");
        var e = Assert.Throws<RegistryException>(() => r.Freeze());
        Assert.Single(e.Errors);
        Assert.Contains("thing 'mod-x.brew'", e.Errors[0].ToString());
        Assert.Contains("thing 'brauhaus'", e.Errors[0].ToString());
        Assert.Contains("mod-x", e.Errors[0].ToString());
        Assert.False(r.IsFrozen);
    }

    [Fact]
    public void AClashBetweenTwoModEntriesIsAnErrorNamingBoth()
    {
        // FNV-1a collision: both keys hash to f409e8ed
        Assert.Equal(Registry.IdFromKey("m.c368724"), Registry.IdFromKey("m.c798200"));
        var r = NewRegistry();
        r.Define("thing", "m.c368724", new ThingDef(), "mod-a");
        r.Define("thing", "m.c798200", new ThingDef(), "mod-b");
        var e = Assert.Throws<RegistryException>(() => r.Freeze());
        Assert.Single(e.Errors);
        Assert.Contains("'m.c368724'", e.Errors[0].ToString());
        Assert.Contains("'m.c798200'", e.Errors[0].ToString());
        Assert.Contains("f409e8ed", e.Errors[0].ToString());
    }

    [Fact]
    public void TheSameIdInAnotherKindIsNoClash()
    {
        var r = NewRegistry();
        r.Define("thing", "mod-x.brew", new ThingDef(), "mod-x");
        r.Define("other", "mod-x.brew", new ThingDef(), "mod-x");
        r.Freeze();
        Assert.Equal(r.Get("thing", "mod-x.brew").Id, r.Get("other", "mod-x.brew").Id);
    }

    [Fact]
    public void MinusOneIsAnError()
    {
        Assert.Equal(-1, Registry.IdFromKey("m.n248369nE"));
        var r = NewRegistry();
        r.Define("thing", "m.n248369nE", new ThingDef(), "mod-x");
        var e = Assert.Throws<RegistryException>(() => r.Freeze());
        Assert.Single(e.Errors);
        Assert.Contains("[mod-x] thing 'm.n248369nE'", e.Errors[0].ToString());
        Assert.Contains("ffffffff", e.Errors[0].ToString());
    }

    [Fact]
    public void ModEntriesLeaveTheChecksumsOfTheOriginalsEntries()
    {
        IReadOnlyList<string> Checksums(bool withMod)
        {
            var r = NewRegistry();
            r.Define("thing", "brauhaus", new ThingDef { Weight = 3 }, "base", originalId: 5);
            r.Define("other", "kiln", new ThingDef(), "base", originalId: 5);
            if (withMod) r.Define("thing", "mod-x.brew", new ThingDef { Next = "brauhaus" }, "mod-x");
            r.Freeze();
            return new[] { r.Get("thing", "brauhaus").Checksum, r.Get("other", "kiln").Checksum };
        }
        Assert.Equal(Checksums(false), Checksums(true));
    }

    [Fact]
    public void TheBaseGameKeepsTheOriginalsIds()
    {
        if (!MatchKit.Available) return;
        foreach (var k in MatchKit.Registry.Kinds)
            foreach (var e in k.Entries)
                if (e.OriginalId is int id)
                {
                    Assert.Equal(id, e.Id);
                    Assert.Same(e, MatchKit.Registry.GetById(k.Name, id));
                }
                else Assert.Equal(Registry.IdFromKey(e.Key), e.Id);
        // every kind the original orders by id is the original's own: no entry of the base game hashes its key
        Assert.All(MatchKit.Registry.Kinds.Where(k => k.OrderedByOriginalId).SelectMany(k => k.Entries), e => Assert.NotNull(e.OriginalId));
    }
}
