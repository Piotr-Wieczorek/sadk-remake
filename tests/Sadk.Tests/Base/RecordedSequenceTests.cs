using Core.Game;
using Sadk.Engine.Content;
using Sadk.Engine.Content.Properties;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using static Sadk.Tests.Base.PropertiesHarness;

namespace Sadk.Tests.Base;

/// <summary>
/// A recorded sequence of property-script statements (excerpts of the shipped scripts in their load order) fed to the
/// bindings without Lua, then frozen; and the vocabulary replay checked against its recording.
/// </summary>
public sealed class RecordedSequenceTests
{
    /// <summary>
    /// <c>global = properties.fn(args)</c> when the first element is set, else <c>properties.fn(args)</c>.
    /// </summary>
    static readonly (string? Assign, string Function, object?[] Args)[] Script =
    {
        // defineTribes.lua
        ("bavarians", "tp_create", new object?[] { "b0d378a3" }),
        // doodads.lua
        ("doodad_chest", "dd_create", new object?[] { "7a45be74" }),
        (null, "dd_setName", new object?[] { G("doodad_chest"), "Chest" }),
        // goods.lua
        ("plank", "gp_create", new object?[] { "c5c945a3" }),
        ("stoneBav", "gp_create", new object?[] { "0000a001" }),
        ("water", "gp_create", new object?[] { "a9676263" }),
        ("corn", "gp_create", new object?[] { "17626a03" }),
        ("weissbeer", "gp_create", new object?[] { "959817bd" }),
        ("sacrificeGood", "gp_create", new object?[] { "0000a002" }),
        (null, "gp_setType", new object?[] { G("sacrificeGood"), 2 }),
        (null, "gp_addCost", new object?[] { G("weissbeer"), G("water"), 1 }),
        (null, "gp_addCost", new object?[] { G("weissbeer"), G("corn"), 1 }),
        (null, "gp_setTransportPriority", new object?[] { G("weissbeer"), G("bavarians"), 7 }),
        // config.lua
        (null, "cfg_setSettlerSpeed", new object?[] { 0.058 }),
        (null, "cfg_setChestDoodadId", new object?[] { G("doodad_chest") }),
        (null, "cfg_setSacrificeGoodId", new object?[] { G("sacrificeGood") }),
        // jobs.lua
        ("good_brewerBav", "gp_create", new object?[] { "0000a003" }),
        (null, "gp_setType", new object?[] { G("good_brewerBav"), 1 }),
        (null, "gp_setSettlerType", new object?[] { G("good_brewerBav"), 0 }),
        ("good_soldierHalberd0", "gp_create", new object?[] { "15e86843" }),
        (null, "gp_setHealth", new object?[] { G("good_soldierHalberd0"), 100 }),
        ("good_bowSoldierCrossBow0", "gp_create", new object?[] { "0000a004" }),
        // remains.lua
        ("remainsMedium", "rm_create", new object?[] { "122489b3" }),
        // buildings.lua
        ("brauhaus", "bp_create", new object?[] { "ef26fb5d" }),
        (null, "bp_setName", new object?[] { G("brauhaus"), "Brauhaus" }),
        (null, "bp_setSize", new object?[] { G("brauhaus"), 6 }),
        (null, "bp_setGoods", new object?[] { G("brauhaus"), G("weissbeer"), 2 }),
        (null, "bp_addFrameCost", new object?[] { G("brauhaus"), G("plank"), 2 }),
        (null, "bp_addCost", new object?[] { G("brauhaus"), G("stoneBav"), 2 }),
        (null, "bp_setStockLimit", new object?[] { G("brauhaus"), 6 }),
        (null, "bp_setWorker", new object?[] { G("brauhaus"), G("good_brewerBav") }),
        (null, "bp_setRemains", new object?[] { G("brauhaus"), G("remainsMedium") }),
        (null, "bp_setProductionTime", new object?[] { G("brauhaus"), 333 }),
        (null, "bp_setRestTime", new object?[] { G("brauhaus"), 55 }),
        (null, "bp_setConstructionPosition", new object?[] { G("brauhaus"), G("bavarians"), 0, -3.0, 1.0 }),
        // military.lua, ship.lua (the warnings of properties-data.md §9 need them for every tribe)
        (null, "mi_setSoldierId", new object?[] { G("bavarians"), 0, 0, G("good_soldierHalberd0") }),
        (null, "mi_setSoldierId", new object?[] { G("bavarians"), 1, 0, G("good_bowSoldierCrossBow0") }),
        (null, "sh_setSpeed", new object?[] { G("bavarians"), 0.06 }),
        (null, "sh_setExpeditionBuilding", new object?[] { G("bavarians"), G("brauhaus") }),
        // sacrifices.lua
        ("sacrifice_beer", "sf_create", new object?[] { "0000b001" }),
        (null, "sf_addCost", new object?[] { G("sacrifice_beer"), G("water"), 20 }),
        (null, "sf_addEffect", new object?[] { G("sacrifice_beer"), 1001, G("weissbeer"), 3, 1 }),
        // tribes.lua
        (null, "tp_addGood", new object?[] { G("bavarians"), G("weissbeer") }),
        (null, "tp_addBuilding", new object?[] { G("bavarians"), G("brauhaus") }),
        (null, "tp_addSacrifice", new object?[] { G("bavarians"), G("sacrifice_beer") }),
    };

    static PropertiesHarness Feed()
    {
        var h = new PropertiesHarness();
        foreach (var (assign, function, args) in Script)
        {
            var result = h.Call(function, args);
            if (assign is not null) h.Assign(assign, result[0]);
        }
        return h;
    }

    [Fact]
    public void TheSequenceBuildsAFrozenRegistry()
    {
        var h = Feed();
        h.Registry.Freeze();

        Assert.Empty(h.Db.Unnamed);
        Assert.Equal(new[] { "brauhaus" }, h.Registry.Entries(BaseKinds.Building).Select(e => e.Key));
        var b = h.Get<BuildingDef>(BaseKinds.Building, "brauhaus");
        Assert.Same(h.Get<GoodDef>(BaseKinds.Good, "weissbeer"), b.Production.Product.Good!.Definition);
        Assert.Equal("good_brewerBav", b.Production.Worker!.Entry!.Key);
        Assert.Equal(333f, b.Production.ProductionTime);
        Assert.Equal(0.058f, h.Db.GameConfig.SettlerSpeed);
        Assert.Equal("weissbeer", h.Get<SacrificeDef>(BaseKinds.Sacrifice, "sacrifice_beer").Effects.Single().Good!.Entry!.Key);
        Assert.Equal(new[] { "water:1" }, h.Get<GoodDef>(BaseKinds.Good, "sacrificeGood").Costs.Select(c => $"{c.Good!.Entry!.Key}:{c.Amount}"));
        // the goods in definition order and in the original's signed id order
        Assert.Equal(new[] { "plank", "stoneBav", "water", "corn", "weissbeer", "sacrificeGood", "good_brewerBav",
                "good_soldierHalberd0", "good_bowSoldierCrossBow0" },
            h.Registry.Entries(BaseKinds.Good).Select(e => e.Key));
        Assert.Equal(new[] { "weissbeer", "water", "plank", "stoneBav", "sacrificeGood", "good_brewerBav",
                "good_bowSoldierCrossBow0", "good_soldierHalberd0", "corn" },
            h.Registry.EntriesByOriginalId(BaseKinds.Good).Select(e => e.Key));
        Assert.Empty(h.Registry.Warnings);
        Assert.Equal(Feed().Registry.Also(r => r.Freeze()).Checksum, h.Registry.Checksum);
    }

    [Fact]
    public void TheVocabularyReplayReturnsTheRecordedIdsAndCatchesADifference()
    {
        var recording = Feed().Db.Creates;
        Assert.Equal(Script.Count(s => s.Function.EndsWith("_create")), recording.Count);

        var replay = new VocabularyReplay(recording);
        foreach (var (_, function, args) in Script)
        {
            var r = replay.Call(function, new LuaArgs(args.Select(a => a is string ? a : null).ToArray()));
            if (function.EndsWith("_create")) Assert.Equal((double)HexId.Parse((string)args[0]!), r.Values.Single());
            else Assert.Empty(r.Values);
        }
        replay.Finish();

        var other = new VocabularyReplay(recording);
        other.Call("tp_create", new LuaArgs(new object?[] { "b0d378a3" }));
        var e = Assert.Throws<LuaBindingException>(() => other.Call("dd_create", new LuaArgs(new object?[] { "00000001" })));
        Assert.Contains("the data stage made dd_create(\"7a45be74\")", e.Message);
        Assert.Throws<LuaBindingException>(() => other.Finish());
    }
}

static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
