using System.Runtime.CompilerServices;
using Sadk.Engine.Assets;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;

namespace Sadk.Tests.Mods;

/// <summary>
/// XML definitions in a mod's data stage (mods.md §14.1): the data-only test mod <c>tests/TestMods/XmlDefsMod</c> defines a
/// tribe, goods and buildings by XML; a mod's XML errors and its unknown placement rules stop the load naming the mod,
/// file, line and building.
/// </summary>
[Collection("harmony")]
public sealed class XmlDefinitionModTests : IDisposable
{
    readonly ModTestKit kit = new();
    public void Dispose() => kit.Dispose();

    ModSet Load(VirtualFileSystem vfs)
    {
        var catalog = kit.Catalog();
        var (order, errors) = LoadOrder.Resolve(catalog, catalog.Mods.Select(m => m.Id).ToArray());
        Assert.Empty(errors);
        return ModSet.Load(kit.Host(vfs, new AssetLoaders()), order);
    }

    static void CopyPackage(string from, string to)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target);
        }
    }

    [Fact]
    public void ADataOnlyModDefinesATribeGoodsAndBuildingsByXml()
    {
        CopyPackage(Path.Combine(AppContext.BaseDirectory, "testmods", "XmlDefsMod"), Path.Combine(kit.ModsFolder, "xmldefs"));
        Assert.True(kit.Catalog().Mods.Single(m => m.Id == "xmldefs").ChangesSimulation);
        using var vfs = new VirtualFileSystem();
        var set = LoadAndCheck(vfs);
        Assert.True(set.Unload().Clean);
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    ModSet LoadAndCheck(VirtualFileSystem vfs)
    {
        var set = Load(vfs);
        var r = set.Registry;
        Assert.True(r.IsFrozen);
        var pit = r.Get(BaseKinds.Building, "xmldefs.brinePit");
        Assert.Equal("xmldefs", pit.Owner);
        var pan = r.Get<BuildingDef>(BaseKinds.Building, "xmldefs.saltPan");
        Assert.Equal(("Salt pan", 7, 6, 12.5f, "xmldefs.salt", 1, 200),
            (pan.Name, pan.Size, pan.Production.WorkingRadius, pan.Production.ProductionTime, pan.Production.Product.Good!.Entry!.Key,
             pan.Production.Product.Amount, pan.Construction.ConstructionTime));
        Assert.Equal("xmldefs.brine", pit.As<BuildingDef>().Production.Product.Good!.Entry!.Key);
        var tribe = r.Get<TribeDef>(BaseKinds.Tribe, "xmldefs.salters");
        Assert.Equal(new[] { "xmldefs.brinePit", "xmldefs.saltPan" }, tribe.Buildings.Select(b => b.Entry!.Key));
        Assert.Equal(new[] { "xmldefs.brine", "xmldefs.salt" }, tribe.Goods.Select(b => b.Entry!.Key));
        Assert.Contains(set.MatchSet, m => m.Id == "xmldefs");
        return set;
    }

    static List<string> LoadErrors(ModTestKit kit, Func<ModSet> load)
    {
        try { load().Unload(); }
        catch (ModLoadException x) { return x.Errors.ToList(); }
        Assert.Fail("no error; log:\n" + string.Join("\n", kit.Log));
        return null!;
    }

    [Fact]
    public void AnXmlErrorStopsTheLoadNamingTheModFileLineAndMember()
    {
        var mod = kit.Mod("bad");
        kit.File(mod, "defs/x.xml", "<Defs>\n  <Good key=\"bad.g\"\n        Nmae=\"G\"/>\n</Defs>\n");
        using var vfs = new VirtualFileSystem();
        var errors = LoadErrors(kit, () => Load(vfs));
        Assert.Contains(errors, e => e.StartsWith("[bad] defs/x.xml:3: good 'bad.g': Nmae: no such member of GoodDef"));
    }

    [Fact]
    public void AnUnknownPlacementRuleStopsTheLoadNamingTheBuilding()
    {
        // without core.game no placement rule is registered
        var mod = kit.Mod("ruled");
        kit.File(mod, "defs/x.xml", """
            <Defs>
              <Building key="ruled.mill"><Placement><Rules><Rule use="placement.nearWater" distance="2"/></Rules></Placement></Building>
            </Defs>
            """);
        using var vfs = new VirtualFileSystem();
        var errors = LoadErrors(kit, () => Load(vfs));
        Assert.Contains("[ruled] building 'ruled.mill': unknown placement rule 'placement.nearWater'", errors);
    }
}
