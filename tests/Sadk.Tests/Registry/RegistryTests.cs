using Sadk.Engine.Registry;

namespace Sadk.Tests.Registry;

using Registry = Sadk.Engine.Registry.Registry;

/// <summary>
/// The registry on definitions of its own (mods.md §6.4, §6.5): keys, references, indices, validation, checksum,
/// freezing.
/// </summary>
public sealed class RegistryTests
{
    public class ThingDef : Def
    {
        int weight = 1;
        string model = "box";
        Ref<ThingDef>? next;

        public int Weight { get => weight; set => Set(ref weight, value); }

        [Presentation]
        public string Model { get => model; set => Set(ref model, value); }

        public Ref<ThingDef>? Next { get => next; set => Set(ref next, value); }

        public DefList<int> Tags { get; } = new();

        public PartSection Part { get; } = new();

        public RefMap<ThingDef, int> Ranks { get; } = new();

        public override void Validate(ValidationContext ctx)
        {
            base.Validate(ctx);
            if (Weight < 0) ctx.Error("weight is negative");
            if (Weight == 0) ctx.Warning("weightless");
        }
    }

    public class PartSection : DefSection
    {
        float speed = 0.5f;

        public float Speed { get => speed; set => Set(ref speed, value); }
    }

    [Presentation]
    public class NoiseDef : Def
    {
        string file = "a.wav";

        public string File { get => file; set => Set(ref file, value); }
    }

    public class YeastDef : AttachedSection
    {
        int amount;

        public int Amount { get => amount; set => Set(ref amount, value); }
    }

    static Registry NewRegistry()
    {
        var r = new Registry();
        r.DefineKind<ThingDef>("thing", "base", orderedByOriginalId: true);
        r.DefineKind<NoiseDef>("noise", "base");
        return r;
    }

    [Fact]
    public void DefinesGetsAndEnumeratesInDefinitionOrder()
    {
        var r = NewRegistry();
        var b = new ThingDef { Weight = 2 };
        r.Define("thing", "b", b, "base");
        r.Define("thing", "a", new ThingDef(), "base");
        r.Define("noise", "b", new NoiseDef(), "base");     // keys are unique per kind only

        Assert.Same(b, r.Get<ThingDef>("thing", "b"));
        Assert.Equal(new[] { "b", "a" }, r.Entries("thing").Select(e => e.Key));
        Assert.True(r.TryGet("noise", "b", out var noise));
        Assert.Equal("base", noise.Owner);
        Assert.False(r.TryGet("thing", "c", out _));
        Assert.Same(b.Entry, r.Get("thing", "b"));
        Assert.Throws<KeyNotFoundException>(() => r.Get("thing", "c"));
    }

    [Fact]
    public void DuplicateKeysIdsAndKindsAreErrors()
    {
        var r = NewRegistry();
        r.Define("thing", "a", new ThingDef(), "base", originalId: 5);
        var key = Assert.Throws<RegistryException>(() => r.Define("thing", "a", new ThingDef(), "mod-x"));
        Assert.Contains("mod-x", key.Message);
        Assert.Contains("'a'", key.Message);
        Assert.Throws<RegistryException>(() => r.Define("thing", "b", new ThingDef(), "mod-x", originalId: 5));
        Assert.Throws<RegistryException>(() => r.DefineKind<ThingDef>("thing", "mod-x"));
        Assert.Throws<RegistryException>(() => r.Define("noise", "n", new ThingDef(), "mod-x"));   // wrong type
        var shared = new ThingDef();
        r.Define("thing", "c", shared, "base");
        Assert.Throws<RegistryException>(() => r.Define("thing", "d", shared, "base"));         // one definition, one entry
    }

    [Fact]
    public void ReferencesResolveAtTheFreezeByKeyAndById()
    {
        var r = NewRegistry();
        var a = new ThingDef { Next = "b" };                         // a key, before b exists
        r.Define("thing", "a", a, "base", originalId: 1);
        var c = new ThingDef { Next = Ref<ThingDef>.ById("thing", 2) };   // an id, before b exists
        r.Define("thing", "c", c, "base");
        var b = new ThingDef();
        r.Define("thing", "b", b, "base", originalId: 2);
        a.Ranks["b"] = 7;

        Assert.False(a.Next!.IsResolved);
        r.Freeze();
        Assert.Same(b, a.Next.Definition);
        Assert.Same(b, c.Next!.Definition);
        Assert.Equal(7, a.Ranks[b]);
    }

    [Fact]
    public void AnUnknownReferenceStopsTheFreezeNamingModEntryAndField()
    {
        var r = NewRegistry();
        var a = new ThingDef();
        a.Part.Speed = 1;
        a.Ranks["ghost"] = 1;
        r.Define("thing", "a", a, "brewery-yeast");
        var e = Assert.Throws<RegistryException>(() => r.Freeze());
        Assert.Single(e.Errors);
        Assert.Contains("brewery-yeast", e.Errors[0].ToString());
        Assert.Contains("thing 'a'", e.Errors[0].ToString());
        Assert.Contains("Ranks[0].Key", e.Errors[0].ToString());
        Assert.Contains("'ghost'", e.Errors[0].ToString());
        Assert.False(r.IsFrozen);
    }

    [Fact]
    public void ARawReferenceMayStayUnresolved()
    {
        var r = NewRegistry();
        var a = new ThingDef();
        r.Define("thing", "a", a, "base");
        var holder = new HolderDef();
        holder.Refs.Add(Ref.Raw(42, "thing"));
        r.DefineKind<HolderDef>("holder", "base");
        r.Define("holder", "h", holder, "base");
        r.Freeze();
        Assert.False(holder.Refs[0].IsResolved);
        Assert.Equal(42, holder.Refs[0].OriginalId);
    }

    public class HolderDef : Def
    {
        public DefList<Ref> Refs { get; } = new();
    }

    [Fact]
    public void IndicesFollowDefinitionOrderAndTheSignedIdOrder()
    {
        var r = NewRegistry();
        r.Define("thing", "pos", new ThingDef(), "base", originalId: 0x12e67603);
        r.Define("thing", "mod", new ThingDef(), "mod-x");                          // no id: the freeze gives it df9e7283
        r.Define("thing", "neg", new ThingDef(), "base", originalId: unchecked((int)0xb0d378a3));
        r.Define("thing", "zero", new ThingDef(), "base", originalId: 0);
        r.Freeze();

        Assert.Equal(new[] { 0, 1, 2, 3 }, r.Entries("thing").Select(e => e.Index));
        // the original's std::map<int, T>: 0x80000000..0xffffffff before 0..0x7fffffff (properties-data.md §2.2)
        // the mod's entry takes its place by the id its key hashes to
        Assert.Equal(new[] { "neg", "mod", "zero", "pos" }, r.EntriesById("thing").Select(e => e.Key));
        Assert.Equal(0, r.Get("thing", "neg").IdIndex);
        Assert.Equal(1, r.Get("thing", "mod").IdIndex);
    }

    [Fact]
    public void ValidationErrorsStopTheFreezeAndWarningsAreKept()
    {
        var r = NewRegistry();
        r.Define("thing", "light", new ThingDef { Weight = 0 }, "base");
        r.Freeze();
        Assert.Single(r.Warnings);
        Assert.Contains("weightless", r.Warnings[0].ToString());

        var bad = NewRegistry();
        bad.Define("thing", "neg", new ThingDef { Weight = -1 }, "mod-x");
        var e = Assert.Throws<RegistryException>(() => bad.Freeze());
        Assert.Contains("[mod-x] thing 'neg': weight is negative", e.Errors[0].ToString());
    }

    static Registry Sample(Action<ThingDef>? change = null, string model = "box")
    {
        var r = NewRegistry();
        var a = new ThingDef { Weight = 3, Model = model };
        a.Tags.Add(4);
        a.Ranks["b"] = 2;
        a.Part.Speed = 0.058f;
        change?.Invoke(a);
        r.Define("thing", "a", a, "base", originalId: 1);
        r.Define("thing", "b", new ThingDef { Next = "a" }, "base", originalId: 2);
        r.Define("noise", "n", new NoiseDef(), "base");
        r.Freeze();
        return r;
    }

    [Fact]
    public void TheChecksumIsStableAndCoversSimulationFieldsOnly()
    {
        var reference = Sample().Checksum;
        Assert.Matches("^[0-9a-f]{64}$", reference);
        Assert.Equal(reference, Sample().Checksum);

        Assert.NotEqual(reference, Sample(a => a.Weight = 4).Checksum);
        Assert.NotEqual(reference, Sample(a => a.Part.Speed = 0.0580001f).Checksum);
        Assert.NotEqual(reference, Sample(a => a.Tags.Add(5)).Checksum);
        Assert.NotEqual(reference, Sample(a => a.Ranks["a"] = 1).Checksum);
        Assert.NotEqual(reference, Sample(a => a.Add(new YeastDef { Amount = 1 })).Checksum);
        // a presentation field and a presentation kind are not part of it
        Assert.Equal(reference, Sample(model: "barrel").Checksum);
        // per entry checksums for naming the first differing entry
        var s = Sample();
        Assert.Matches("^[0-9a-f]{64}$", s.Get("thing", "a").Checksum);
        Assert.Equal("", s.Get("noise", "n").Checksum);
    }

    [Fact]
    public void ThePresentationKindDoesNotEnterTheChecksum()
    {
        var a = NewRegistry();
        a.Define("thing", "t", new ThingDef(), "base");
        a.Freeze();
        var b = NewRegistry();
        b.Define("thing", "t", new ThingDef(), "base");
        b.Define("noise", "extra", new NoiseDef { File = "b.wav" }, "texture-pack");
        b.Freeze();
        Assert.Equal(a.Checksum, b.Checksum);
    }

    [Fact]
    public void AfterTheFreezeEverythingIsReadOnly()
    {
        var r = Sample();
        var a = r.Get<ThingDef>("thing", "a");
        Assert.True(r.IsFrozen);
        Assert.Throws<RegistryFrozenException>(() => a.Weight = 9);
        Assert.Throws<RegistryFrozenException>(() => a.Model = "x");
        Assert.Throws<RegistryFrozenException>(() => a.Part.Speed = 1);
        Assert.Throws<RegistryFrozenException>(() => a.Tags.Add(1));
        Assert.Throws<RegistryFrozenException>(() => a.Ranks["a"] = 1);
        Assert.Throws<RegistryFrozenException>(() => a.Add(new YeastDef()));
        Assert.Throws<RegistryFrozenException>(() => r.Define("thing", "z", new ThingDef(), "base"));
        Assert.Throws<RegistryFrozenException>(() => r.Rename(a.Entry!, "zz"));
        Assert.Throws<RegistryFrozenException>(() => r.Replace(a.Entry!, new ThingDef()));
        Assert.Throws<RegistryFrozenException>(() => r.DefineKind<ThingDef>("other", "base"));
        Assert.Throws<RegistryFrozenException>(() => r.Freeze());
        Assert.Equal(3, a.Weight);
    }

    [Fact]
    public void RenameAndReplaceKeepReferences()
    {
        var r = NewRegistry();
        var a = new ThingDef();
        var e = r.Define("thing", "thing_00000001", a, "base", originalId: 1);
        var b = new ThingDef { Next = Ref<ThingDef>.To(e) };
        r.Define("thing", "b", b, "base");
        r.Rename(e, "a");
        Assert.Same(e, r.Get("thing", "a"));
        Assert.False(r.TryGet("thing", "thing_00000001", out _));
        Assert.Throws<RegistryException>(() => r.Rename(e, "b"));

        var replacement = new ThingDef { Weight = 9 };
        r.Replace(e, replacement);
        Assert.Null(a.Entry);
        Assert.Same(e, replacement.Entry);
        r.Freeze();
        Assert.Equal(9, b.Next!.Definition.Weight);
        Assert.Equal(0, e.Index);
    }

    [Fact]
    public void ComponentsAddToExistingTypes()
    {
        var r = NewRegistry();
        var a = new ThingDef();
        r.Define("thing", "a", a, "base");
        r.Get<ThingDef>("thing", "a").Add(new YeastDef { Amount = 1 });
        a.Get<YeastDef>().Amount = 2;
        r.Freeze();
        Assert.True(a.TryGet<YeastDef>(out var y));
        Assert.Equal(2, y.Amount);
        Assert.Throws<RegistryFrozenException>(() => y.Amount = 3);
    }

    [Fact]
    public void SameTargetComparesEntriesIdsAndKeys()
    {
        var r = NewRegistry();
        var e = r.Define("thing", "a", new ThingDef(), "base", originalId: 7);
        Assert.True(Ref<ThingDef>.To(e).SameTarget(Ref<ThingDef>.ById("thing", 7)));
        Assert.True(Ref<ThingDef>.To(e).SameTarget(Ref<ThingDef>.ByKey("a")));
        Assert.False(Ref<ThingDef>.To(e).SameTarget(Ref<ThingDef>.ById("thing", 8)));
        Assert.False(Ref<ThingDef>.ById("thing", 7).SameTarget(Ref<ThingDef>.ById("noise", 7)));
        Assert.False(Ref<ThingDef>.To(e).SameTarget(null));
    }
}
