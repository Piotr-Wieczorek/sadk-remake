using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;
using static Sadk.Tests.Base.PropertiesHarness;

namespace Sadk.Tests.Base;

/// <summary>
/// <c>X_createNamed(name)</c>: ids derived from names, deterministic, without accidental collisions.
/// </summary>
public sealed class NamedIdsTests
{
    [Fact]
    public void TheStartIsTheFnv1aHashOfKindAndKey()
    {
        // the published FNV-1a 32 test vector: "a" → 0xe40c292c
        Assert.Equal(0xe40c292cu, FnvOf("a"));
        Assert.Equal(FnvOf("pattern:marble.marble_00"), NamedIds.Start("pattern", "marble.marble_00"));
        Assert.NotEqual(NamedIds.Start("pattern", "marble.a"), NamedIds.Start("doodad", "marble.a"));
    }

    static uint FnvOf(string s)
    {
        uint h = 2166136261;
        foreach (var b in System.Text.Encoding.UTF8.GetBytes(s)) h = unchecked((h ^ b) * 16777619);
        return h;
    }

    [Fact]
    public void ATakenIdMovesOnAlongTheSequence()
    {
        uint start = 0x1234;
        int first = unchecked((int)start), second = unchecked((int)NamedIds.Next(start)), third = unchecked((int)NamedIds.Next(NamedIds.Next(start)));
        Assert.Equal(first, NamedIds.Find(start, _ => false, 0));
        Assert.Equal(second, NamedIds.Find(start, id => id == first, 1));
        Assert.Equal(third, NamedIds.Find(start, id => id == first || id == second, 2));
    }

    [Fact]
    public void MinusOneIsNeverHandedOut()
    {
        Assert.Equal(unchecked((int)NamedIds.Next(0xffffffff)), NamedIds.Find(0xffffffff, _ => false, 0));
    }

    [Fact]
    public void AFullKindHasNoId()
    {
        Assert.Null(NamedIds.Find(0, _ => false, NamedIds.Usable));
    }

    [Fact]
    public void TheSequenceHasFullPeriodOnASmallerModulus()
    {
        // the same Hull-Dobell conditions on 2^16: every value exactly once
        var seen = new HashSet<uint>();
        uint x = 7;
        for (int i = 0; i < 1 << 16; i++) { Assert.True(seen.Add(x & 0xffff)); x = (x * 1664525u + 1013904223u) & 0xffff; }
    }

    [Fact]
    public void CreateNamedQualifiesTheNameWithTheModAndIsStable()
    {
        var h = new PropertiesHarness();
        var r = h.Call("pa_createNamed", "marble_00");
        int id = (int)(double)r[0]!;
        var e = h.Registry.GetByOriginalId(BaseKinds.Pattern, id);
        Assert.Equal("base.marble_00", e.Key);
        Assert.IsType<PatternDef>(e.Definition);
        Assert.Equal(unchecked((int)NamedIds.Start(BaseKinds.Pattern, "base.marble_00")), id);
        // the same name again: the same id (a pointer table gets a new record, as pa_create over an id)
        Assert.Equal(id, (int)(double)h.Call("pa_createNamed", "marble_00")[0]!);
        // a fresh database computes the same id
        Assert.Equal(id, (int)(double)new PropertiesHarness().Call("pa_createNamed", "base.marble_00")[0]!);
        // a global assigned the id does not rename a named record
        h.Assign("pattern_marble", r[0]);
        Assert.Equal("base.marble_00", h.Registry.GetByOriginalId(BaseKinds.Pattern, id).Key);
    }

    [Fact]
    public void ACollisionWithAnExistingIdTakesTheNextOfTheSequence()
    {
        var h = new PropertiesHarness();
        uint start = NamedIds.Start(BaseKinds.Pattern, "base.taken");
        h.Call("pa_create", start.ToString("x8"));                     // something already holds the derived id
        int id = (int)(double)h.Call("pa_createNamed", "taken")[0]!;
        Assert.Equal(unchecked((int)NamedIds.Next(start)), id);
    }

    [Fact]
    public void AnEmptyNameIsALuaError() =>
        Assert.Throws<LuaBindingException>(() => new PropertiesHarness().Call("pa_createNamed", ""));

    [Fact]
    public void AHexCreateOfAnotherModsNamedIdIsALuaErrorNotATakeover()
    {
        // a mod without dependencies loads first and derives its id; core.game's script creates that id with hex later
        var h = new PropertiesHarness();
        h.Db.Owner = "marble";
        int id = (int)(double)h.Call("pa_createNamed", "marble_00")[0]!;
        h.Db.Owner = "core.game";
        var e = Assert.Throws<LuaBindingException>(() => h.Call("pa_create", ((uint)id).ToString("x8")));
        Assert.Contains("marble.marble_00", e.Message);
        Assert.Equal("marble", h.Registry.GetByOriginalId(BaseKinds.Pattern, id).Owner);
        // the same mod may still create over its own id
        h.Db.Owner = "marble";
        h.Call("pa_create", ((uint)id).ToString("x8"));
    }

    [Fact]
    public void TheReplayAnswersNamedCreatesToo()
    {
        var h = new PropertiesHarness();
        var id = (double)h.Call("dd_createNamed", "rock")[0]!;
        var replay = new VocabularyReplay(h.Db.Creates);
        Assert.Equal(new object?[] { id }, replay.Call("dd_createNamed", new LuaArgs(new object?[] { "rock" })).Values);
        replay.Finish();
    }
}
