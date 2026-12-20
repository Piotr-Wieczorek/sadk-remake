using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Sadk.Tests.Simulation;

/// <summary>
/// The slot's one spelling beside its deprecated names (<see cref="SlotAttribute"/>, <see cref="SlotImplementationAttribute"/>;
/// docs/remake/mods.md §14): the registry a contract declares tells a rule from a piece, the two spellings resolve to the
/// same stacks and meet in one slot, and each spelling's mistakes are named in its own words.
/// </summary>
public sealed class SlotSpellingTests
{
    [Slot("spell.answer")]
    public interface INewRule { int Answer(); }

    [SlotImplementation]
    public sealed class NewBase : INewRule { public int Answer() => 1; }

    [SlotImplementation]
    public sealed class NewLayer(INewRule below) : INewRule { public int Answer() => below.Answer() + 10; }

    [Slot("spell.pieces", Pieces = true)]
    public interface INewPiece { string Say(); }

    [SlotImplementation("spell.a")]
    public sealed class NewPieceA : INewPiece { public string Say() => "a"; }

    [SlotImplementation("spell.a")]
    public sealed class NewPieceAWrapped(INewPiece below) : INewPiece { public string Say() => below.Say() + "+"; }

#pragma warning disable SADK0005 // the deprecated names are what is tested
    [GameRule("spell.old")]
    public interface IOldRule { int Answer(); }

    [Rule]
    public sealed class OldBase : IOldRule { public int Answer() => 2; }

    // a layer in the new spelling over a rule declared under the old name
    [SlotImplementation]
    public sealed class NewOverOld(IOldRule below) : IOldRule { public int Answer() => below.Answer() * 3; }

    // a layer under the old name over a rule declared in the new spelling
    [Rule]
    public sealed class OldOverNew(INewRule below) : INewRule { public int Answer() => below.Answer() * 5; }

    [NamedContract("spell.oldPieces")]
    public interface IOldPiece { string Say(); }

    [Named("spell.b")]
    public sealed class OldPieceB : IOldPiece { public string Say() => "b"; }

    [SlotImplementation("spell.c")]
    public sealed class NewPieceInOldRegistry : IOldPiece { public string Say() => "c"; }

    [Named("spell.d")]
    public sealed class OldPieceInNewRegistry : INewPiece { public string Say() => "d"; }

    [Rule]
    public sealed class OldWithoutContract;

    [Named("spell.loose")]
    public sealed class OldPieceWithoutContract;
#pragma warning restore SADK0005

    [SlotImplementation("spell.named")]
    public sealed class RuleWithAName : INewRule { public int Answer() => 0; }

    [SlotImplementation]
    public sealed class PieceWithoutAName : INewPiece { public string Say() => ""; }

    [SlotImplementation("spell.both")]
    public sealed class RuleAndPiece : INewRule, INewPiece
    {
        public int Answer() => 0;
        public string Say() => "";
    }

    [SlotImplementation]
    public sealed class WithoutContract;

    static (RuleSet Rules, NamedImplementations Named, List<string> Problems) Resolve(params (string Owner, Type[] Types)[] sources)
    {
        var problems = new Diagnostics();
        var s = sources.Select(x => (x.Owner, (IReadOnlyList<Type>)x.Types)).ToList();
        var rules = RuleSet.Resolve(s, null, problems);
        var named = NamedImplementations.Resolve(s, problems);
        return (rules, named, problems.Texts());
    }

    [Fact]
    public void TheRegistryTellsARuleFromAPiece()
    {
        var (rules, named, problems) = Resolve(("base", new[] { typeof(NewBase), typeof(NewPieceA) }), ("mod", new[] { typeof(NewLayer), typeof(NewPieceAWrapped) }));
        Assert.Empty(problems);
        Assert.Equal("spell.answer", RuleSet.NameOf(typeof(INewRule)));
        Assert.Null(RuleSet.NameOf(typeof(INewPiece)));
        Assert.Equal(11, rules.Get<INewRule>().Answer());
        Assert.Equal("spell.answer=base:" + typeof(NewBase).FullName + ">mod:" + typeof(NewLayer).FullName, rules.Find("spell.answer")!.ToString());
        Assert.True(named.TryGet<INewPiece>("spell.pieces", "spell.a", out var piece));
        Assert.Equal("a+", piece.Say());
        // a piece is no rule and a rule no piece
        Assert.Null(rules.Find("spell.pieces"));
        Assert.Null(named.Registry("spell.answer"));
    }

    [Fact]
    public void TheTwoSpellingsMeetInOneSlot()
    {
        var (rules, named, problems) = Resolve(
            ("base", new[] { typeof(OldBase), typeof(NewBase), typeof(OldPieceB), typeof(NewPieceA) }),
            ("mod", new[] { typeof(NewOverOld), typeof(OldOverNew), typeof(NewPieceInOldRegistry), typeof(OldPieceInNewRegistry) }));
        Assert.Empty(problems);
        Assert.Equal(6, rules.Get<IOldRule>().Answer());
        Assert.Equal(5, rules.Get<INewRule>().Answer());
        Assert.Equal(new[] { "spell.b", "spell.c" }, named.Registry("spell.oldPieces")!.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.Equal(new[] { "spell.a", "spell.d" }, named.Registry("spell.pieces")!.Entries.Select(e => e.Name).Order(StringComparer.Ordinal));
        // the records are the same form in either spelling: name=owner:class>owner:class
        Assert.Equal($"spell.old=base:{typeof(OldBase).FullName}>mod:{typeof(NewOverOld).FullName}", rules.Find("spell.old")!.ToString());
    }

    [Fact]
    public void EachSpellingsMistakesAreNamedInItsOwnWords()
    {
        string One(Type t) => Assert.Single(Resolve(("base", new[] { typeof(NewBase), typeof(NewPieceA) }), ("m", new[] { t })).Problems);
        Assert.Equal($"[m] {typeof(RuleWithAName).FullName}: a rule's [SlotImplementation] takes no name (the slot's is the rule's); it names spell.named", One(typeof(RuleWithAName)));
        Assert.Equal($"[m] {typeof(PieceWithoutAName).FullName}: a [SlotImplementation] class of a piece registry needs a name", One(typeof(PieceWithoutAName)));
        Assert.Equal($"[m] {typeof(RuleAndPiece).FullName}: a [SlotImplementation] implements exactly one slot interface (one with [Slot]); it implements 2", One(typeof(RuleAndPiece)));
        Assert.Equal($"[m] {typeof(WithoutContract).FullName}: a [SlotImplementation] implements exactly one slot interface (one with [Slot]); it implements 0", One(typeof(WithoutContract)));
        // the deprecated names keep the words they had
        Assert.Equal($"[m] {typeof(OldWithoutContract).FullName}: a [Rule] implements exactly one rule interface (one with [GameRule]); it implements 0", One(typeof(OldWithoutContract)));
        Assert.Equal($"[m] {typeof(OldPieceWithoutContract).FullName}: a [Named] class implements exactly one named contract (one with [NamedContract]); it implements 0", One(typeof(OldPieceWithoutContract)));
    }
}

/// <summary>
/// The one check of the definitions' uses of pieces (<see cref="SlotUses.Check"/>, <see cref="SlotOfAttribute"/>) on a
/// slot kind and a definition type the engine does not know: a mod's registry of pieces named by a mod's own definition,
/// through a member, a list, a bare name, a section and an attached section.
/// </summary>
public sealed class SlotUsesTests
{
    [Slot("shrine.blessing", Pieces = true)]
    public interface IBlessing : ISlotUseCheck { }

    [SlotImplementation("shrine.rain")]
    public sealed class Rain : IBlessing
    {
        public IEnumerable<string> CheckParameters(SlotUse use, Sadk.Engine.Registry.Registry registry) =>
            use.Int("drops", 1) < 1 ? new[] { "drops must be 1 or more" } : Array.Empty<string>();
    }

    // a piece that checks nothing: a contract need not be an ISlotUseCheck
    [Slot("shrine.song", Pieces = true)]
    public interface ISong { }

    [SlotImplementation("shrine.hymn")]
    public sealed class Hymn : ISong;

    public sealed class AltarSection : DefSection
    {
        [SlotOf("shrine.blessing", What = "blessing")]
        public SlotUse Blessing { get; set; } = new();
    }

    public sealed class ChoirSection : AttachedSection
    {
        [SlotOf("shrine.song", What = "song", Unknown = "nobody sings {name}{at}")]
        public string Song { get; set; } = "";
    }

    public sealed class ShrineDef : Def
    {
        [SlotOf("shrine.blessing", What = "blessing", Unique = true, Problem = "the blessing {name} of {use}: {problem}")]
        public DefList<SlotUse> Blessings { get; } = new();

        public AltarSection Altar { get; } = new();

        // not marked: not a use of a piece, whatever it names
        public SlotUse Other { get; set; } = new("shrine.nothing");
    }

    static List<string> Check(Action<ShrineDef> shape)
    {
        var registry = new Sadk.Engine.Registry.Registry();
        BaseKinds.Register(registry, "engine");
        registry.DefineKind<ShrineDef>("shrine", "shrinemod");
        var shrine = new ShrineDef();
        shape(shrine);
        registry.Define("shrine", "shrinemod.first", shrine, "shrinemod");
        registry.Freeze();
        var problems = new Diagnostics();
        var named = NamedImplementations.Resolve(new[] { ("shrinemod", (IReadOnlyList<Type>)new[] { typeof(Rain), typeof(Hymn) }) }, problems);
        SlotUses.Check(registry, named, problems);
        return problems.Texts();
    }

    [Fact]
    public void AModsDefinitionTypeNamesAModsPiecesAndTheLoadChecksThem()
    {
        Assert.Empty(Check(_ => { }));
        Assert.Empty(Check(s =>
        {
            s.Blessings.Add(new SlotUse("shrine.rain", ("drops", "3")));
            s.Altar.Blessing = new SlotUse("shrine.rain");
            s.Add(new ChoirSection { Song = "shrine.hymn" });
        }));
        // in the order the type declares the members: the list (an unknown name in the default words, the member's own
        // words for a problem, a second listing), the section's use, the attached section's bare name in its own words
        Assert.Equal(new[]
        {
            "[shrinemod] shrine 'shrinemod.first': unknown blessing 'shrine.snow'",
            "[shrinemod] shrine 'shrinemod.first': the blessing shrine.rain of shrine.rain(drops=0): drops must be 1 or more",
            "[shrinemod] shrine 'shrinemod.first': the blessing shrine.rain is listed twice",
            "[shrinemod] shrine 'shrinemod.first': unknown blessing 'shrine.fog'",
            "[shrinemod] shrine 'shrinemod.first': nobody sings shrine.dirge",
        }, Check(s =>
        {
            s.Blessings.Add(new SlotUse("shrine.snow"));
            s.Blessings.Add(new SlotUse("shrine.rain", ("drops", "0")));
            s.Blessings.Add(new SlotUse("shrine.rain"));
            s.Altar.Blessing = new SlotUse("shrine.fog");
            s.Add(new ChoirSection { Song = "shrine.dirge" });
        }));
        // a parameter the piece cannot read is its problem too
        Assert.Equal("[shrinemod] shrine 'shrinemod.first': the blessing shrine.rain of shrine.rain(drops=x): shrine.rain: parameter drops=\"x\" is not an integer",
            Assert.Single(Check(s => s.Blessings.Add(new SlotUse("shrine.rain", ("drops", "x"))))));
    }

    [Fact]
    public void TheUsesOfADefinitionAreItsMarkedMembers()
    {
        var shrine = new ShrineDef();
        shrine.Blessings.Add(new SlotUse("shrine.rain"));
        shrine.Altar.Blessing = new SlotUse("shrine.sun");
        shrine.Add(new ChoirSection { Song = "shrine.hymn" });
        Assert.Equal(new[] { ("shrine.blessing", "shrine.rain"), ("shrine.blessing", "shrine.sun"), ("shrine.song", "shrine.hymn") },
            SlotUses.Of(shrine).Select(s => (s.Slot.Registry, s.Use.Use)));
    }
}
