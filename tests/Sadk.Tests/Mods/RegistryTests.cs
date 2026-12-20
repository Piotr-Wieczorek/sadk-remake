using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// The one shape of the open registries (mods.md §14.5): <see cref="Registry{T}"/> by name, owner, order and scope,
/// <see cref="RegistrySet"/> with its nested scopes and its current scope, and the service containers
/// (<see cref="ServiceContainer"/>, <see cref="ScopeService{TScope}"/>).
/// </summary>
public sealed class RegistryTests
{
    static readonly RegistryKey<string> ByName = new("test.byName");
    static readonly RegistryKey<string> ByRegistration = new("test.byRegistration", RegistryTie.Registration);
    static readonly RegistryKey<Func<string>> Factories = new("test.factories") { DefaultOrder = 1000 };

    static IEnumerable<string> Names<T>(Registry<T> r) => r.Entries.Select(e => e.Name);

    [Fact]
    public void EntriesAreListedByOrderThenByNameOrByFirstRegistration()
    {
        using var set = new RegistrySet("test");
        foreach (var key in new[] { ByName, ByRegistration })
        {
            set.Register(key, "zebra", "z", "base", 100);
            set.Register(key, "apple", "a", "base", 100);
            set.Register(key, "early", "e", "base", 50);
        }
        Assert.Equal(new[] { "early", "apple", "zebra" }, Names(set.Get(ByName)));
        Assert.Equal(new[] { "early", "zebra", "apple" }, Names(set.Get(ByRegistration)));
        Assert.Equal(new[] { "early base 50", "zebra base 100", "apple base 100" }, set.Get(ByRegistration).Dump());
    }

    [Fact]
    public void ALaterRegistrationOfANameCoversTheEarlierUntilItGoes()
    {
        using var set = new RegistrySet("test");
        var r = set.Get(ByRegistration);
        set.Register(ByRegistration, "first", "base first", "base");
        set.Register(ByRegistration, "second", "base second", "base");
        var covering = set.Register(ByRegistration, "first", "mod first", "mod", order: 0);
        // the covering entry keeps the name's place among those of its order, and is the mod's
        Assert.Equal(new[] { "first", "second" }, Names(r));
        Assert.Equal(("mod first", "mod"), (r.Find("first")!.Value, r.Find("first")!.Owner));
        covering.Dispose();
        covering.Dispose();   // once is enough
        Assert.Equal(("base first", "base"), (r.Find("first")!.Value, r.Find("first")!.Owner));
        Assert.True(r.TryGet("second", out var second) && second == "base second");
        Assert.False(r.TryGet("third", out _));
    }

    [Fact]
    public void AModsEntriesGoByItsIdWithoutAHandle()
    {
        using var set = new RegistrySet("test");
        int changes = 0;
        set.Get(ByName).Changed += () => changes++;
        set.For("base").Register(ByName, "kept", "k");
        set.For("mod").Register(ByName, "kept", "covered by the mod");
        set.For("mod").Register(ByName, "mod.own", "m");
        set.For("mod").Register(Factories, "mod.factory", () => "made");
        Assert.Equal(3, changes);
        set.RemoveOwner("mod");
        Assert.Equal(4, changes);
        Assert.Equal(new[] { "kept base 0" }, set.Get(ByName).Dump());
        Assert.Empty(set.Get(Factories).Entries);
        Assert.Equal(new[] { "[test.byName]", "kept base 0" }, set.Dump());
    }

    [Fact]
    public void AnEntryWithoutAnOrderTakesTheKeysDefault()
    {
        using var set = new RegistrySet("test");
        set.Register(Factories, "mod.part", () => "mod", "mod");
        set.Register(Factories, "base.part", () => "base", "base", order: 0);
        Assert.Equal(new[] { "base.part base 0", "mod.part mod 1000" }, set.Get(Factories).Dump());
    }

    [Fact]
    public void AnEntryGoesRightAfterOrBeforeTheEntryItNames()
    {
        using var set = new RegistrySet("test");
        set.Register(ByRegistration, "a", "", "base", 100);
        set.Register(ByRegistration, "b", "", "base", 200);
        set.Register(ByRegistration, "c", "", "base", 300);
        set.Register(ByRegistration, "afterA", "", "mod", 900, after: "a");
        set.Register(ByRegistration, "afterA2", "", "mod", 900, after: "a");
        set.Register(ByRegistration, "beforeC", "", "mod", 0, before: "c");
        set.Register(ByRegistration, "lost", "", "mod", 250, after: "nobody");
        Assert.Equal(new[] { "a", "afterA", "afterA2", "b", "lost", "beforeC", "c" }, Names(set.Get(ByRegistration)));
    }

    [Fact]
    public void AWrapperGetsTheEntryBelowAndGoesWithItsOwner()
    {
        using var set = new RegistrySet("test");
        var r = set.Get(Factories);
        // a wrapper of a name nobody registers does nothing until somebody does
        set.Wrap(Factories, "greeting", below => () => below() + ", wrapped", "mod");
        Assert.Null(r.Find("greeting"));
        set.Register(Factories, "greeting", () => "hello", "base", order: 5);
        set.Wrap(Factories, "greeting", below => () => below() + " twice", "other");
        var entry = r.Find("greeting")!;
        Assert.Equal("hello, wrapped twice", entry.Value());
        // the entry stays the base's, at its order
        Assert.Equal(("base", 5), (entry.Owner, entry.Order));
        set.RemoveOwner("mod");
        Assert.Equal("hello twice", r.Find("greeting")!.Value());
    }

    [Fact]
    public void AScopeSeesTheSetsEntriesAndItsOwnGoWithIt()
    {
        using var set = new RegistrySet("set");
        set.Register(ByName, "base", "of the set", "base");
        set.Register(ByName, "covered", "of the set", "base");
        var match = set.OpenScope("match");
        match.Register(ByName, "covered", "of the match", "mod");
        match.Register(ByName, "match.only", "of the match", "mod");
        match.Wrap(ByName, "base", below => below + ", wrapped in the match", "mod");
        Assert.Equal(new[] { "base", "covered", "match.only" }, Names(match.Get(ByName)));
        Assert.Equal("of the set, wrapped in the match", match.Get(ByName).Find("base")!.Value);
        Assert.Equal("of the match", match.Get(ByName).Find("covered")!.Value);
        // the set itself is untouched, and a later registration in the set reaches the scope
        Assert.Equal(new[] { "base", "covered" }, Names(set.Get(ByName)));
        set.Register(ByName, "late", "of the set", "base");
        Assert.Contains("late", Names(match.Get(ByName)));
        Assert.Contains("match.only mod 0", match.Dump());
        match.Dispose();
        Assert.Equal(new[] { "base", "covered", "late" }, Names(set.Get(ByName)));
        Assert.Equal("of the set", set.Get(ByName).Find("covered")!.Value);
    }

    [Fact]
    public void TheCurrentScopeIsTheThreadsThenTheActiveOne()
    {
        using var mine = new RegistrySet("test");
        var before = RegistrySet.Current;
        using (RegistrySet.Use(mine))
        {
            Assert.Same(mine, RegistrySet.Current);
            Assert.Same(mine.Get(ByName), ByName.Current);
            // another thread does not see this thread's scope
            RegistrySet? elsewhere = null;
            var thread = new Thread(() => elsewhere = RegistrySet.Current);
            thread.Start();
            thread.Join();
            Assert.NotSame(mine, elsewhere);
        }
        Assert.Same(before, RegistrySet.Current);
    }

    [Fact]
    public void TwoKeysOfOneNameWithDifferentEntryTypesAreRefused()
    {
        using var set = new RegistrySet("test");
        set.Get(ByName);
        Assert.Throws<InvalidOperationException>(() => set.Get(new RegistryKey<int>("test.byName")));
    }

    interface IClock { string Now { get; } }

    sealed class Clock(string now) : IClock { public string Now => now; }

    [Fact]
    public void AServiceIsWrappedOrReplacedPerScope()
    {
        using var set = new RegistrySet("test");
        var key = new RegistryKey<ScopeService<string>>("test.services", RegistryTie.Registration);
        set.Register(key, "mod.wrap", ScopeService<string>.Of<IClock>((scope, below) => new Clock($"{below?.Now ?? "none"} wrapped for {scope}")), "mod");
        set.Register(key, "mod.keep", ScopeService<string>.Of<IClock>((_, _) => null), "mod");   // null: leaves the one in place
        // a scope with a service of its own: wrapped
        var services = new ServiceContainer();
        services.Provide<IClock>(new Clock("base"));
        ScopeService<string>.ApplyAll(set.Get(key), "match 1", services);
        Assert.Equal("base wrapped for match 1", services.Get<IClock>()!.Now);
        // a scope without one: the mod's is the service
        var empty = new ServiceContainer();
        ScopeService<string>.ApplyAll(set.Get(key), "match 2", empty);
        Assert.Equal("none wrapped for match 2", empty.Get<IClock>()!.Now);
        Assert.Equal(new[] { (typeof(IClock), typeof(Clock)) }, empty.Offered);
        // without the mod the next scope has its own again
        set.RemoveOwner("mod");
        var later = new ServiceContainer();
        later.Provide<IClock>(new Clock("base"));
        ScopeService<string>.ApplyAll(set.Get(key), "match 3", later);
        Assert.Equal("base", later.Get<IClock>()!.Now);
    }

    [Fact]
    public void AnOfferTakenBackLeavesTheServiceBelow()
    {
        var services = new ServiceContainer();
        Assert.Null(services.Get<IClock>());
        using var below = services.Provide<IClock>(new Clock("below"));
        var over = services.Wrap<IClock>(b => new Clock(b!.Now + " and over"));
        Assert.Equal("below and over", services.Get<IClock>()!.Now);
        over!.Dispose();
        Assert.Equal("below", services.Get<IClock>()!.Now);
        services.Clear();
        Assert.Null(services.Get<IClock>());
    }
}
