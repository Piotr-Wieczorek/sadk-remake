using Core.Game.Logic;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using ContentRegistry = Sadk.Engine.Registry.Registry;

namespace Sadk.Tests.Simulation.Kernels;

/// <summary>
/// A small frozen registry for the kernel tests: goods with the original's ids (tribes-content.md), the building lists
/// of the doc examples (village-buildings.md §6: woodcutter plank 1 / plank 1, bakery plank 2 / stoneScots 2) and a
/// Scots-like tribe whose goods list orders the food alternatives differently from the group's own cost list. The values
/// are test fixtures written from the docs, not data the code reads.
/// </summary>
sealed class KernelContent
{
    readonly ContentRegistry registry = new();

    public KernelContent()
    {
        BaseKinds.Register(registry, "engine");
        Plank = Good("plank", 0xc5c945a3);
        Stone = Good("stone", 0x55e952d3);
        StoneScots = Good("stoneScots", 0x409ed753);
        StoneBav = Good("stoneBav", 0x733f1e03);
        Corn = Good("corn", 0x17626a03);
        EgyptCorn = Good("egyptCorn", 0x4a852f49);
        Flour = Good("flour", 0xe70c72d3);
        Bread = Good("bread", 0x90ab8923);
        FishScots = Good("fishScots", 0x5fa2d953);
        SheepHam = Good("sheepHam", 0xca724c43);
        FoodScots = Good("foodScots", 0xff351463, GoodType.EitherGroup);
        CoalScots = Good("coalScots", 0x9d676ab3);
        Helper = Good("good_helper", 0x7bff15ce, GoodType.Settler);
        Mutton = Good("mutton", 0x0000_1234);

        Def(Flour).Costs.AddAmount(R(Corn), 1);
        Def(Bread).Costs.AddAmount(R(Flour), 1);
        Def(Bread).Costs.AddAmount(R(Corn), 1);
        Def(FoodScots).Costs.AddAmount(R(FishScots), 1);
        Def(FoodScots).Costs.AddAmount(R(Bread), 1);
        Def(FoodScots).Costs.AddAmount(R(SheepHam), 1);
        Def(CoalScots).Costs.AddAmount(R(FoodScots), 1);
        Def(Corn).Add(new GoodRulesDef { DoubledByCornSacrifice = true });

        Woodcutter = Building("woodCutter", 0x2001, b =>
        {
            b.Construction.FrameCost.AddAmount(R(Plank), 1);
            b.Construction.Cost.AddAmount(R(Plank), 1);
        });
        Bakery = Building("bakery", 0x2002, b =>
        {
            b.Construction.FrameCost.AddAmount(R(Plank), 2);
            b.Construction.Cost.AddAmount(R(StoneScots), 2);
            b.Production.Product = new GoodAmount(R(Bread), 1);
            b.Production.ProductionTime = 333f;
            b.Production.StockLimit = 6;
        });
        Farm = Building("farm", 0x2003, b =>
        {
            b.Production.Product = new GoodAmount(R(Corn), 1);
            b.Production.WorkingMode = BuildingWorkingMode.Farming;
            b.Production.ProductionTime = 83f;
        });
        Mill = Building("mill", 0x2004, b =>
        {
            b.Production.Product = new GoodAmount(R(Flour), 1);
            b.Production.ProductionTime = 333f;
        });
        CoalMine = Building("coalMine", 0x2005, b =>
        {
            b.Size = 8;
            b.Production.Product = new GoodAmount(R(CoalScots), 1);
            b.Production.StockLimit = 2;
        });
        SheepBreeding = Building("sheepBreeding", 0x2006, b =>
        {
            b.Production.WorkingMode = BuildingWorkingMode.AnimalBreeding;
            b.Production.ProductionTime = 100f;
        });
        Tower = Building("towerBav", 0x2007, b =>
        {
            b.Health = 80;
            b.Production.StockLimit = 4;
            b.Production.Product = new GoodAmount(R(Bread), 1);
        });
        TwoFrameGoods = Building("twoFrameGoods", 0x2008, b =>
        {
            b.Construction.FrameCost.AddAmount(R(Plank), 2);
            b.Construction.FrameCost.AddAmount(R(StoneScots), 3);
            b.Construction.Cost.AddAmount(R(Plank), 1);
            b.Construction.Cost.AddAmount(R(StoneScots), 4);
        });
        NoFrame = Building("noFrame", 0x2009, b => b.Construction.Cost.AddAmount(R(Plank), 3));

        var scots = new TribeDef { Name = "Scots" };
        foreach (var g in new[] { Plank, StoneScots, Corn, Flour, SheepHam, Bread, FishScots, CoalScots })
            scots.Goods.Add(R(g));
        registry.Define(BaseKinds.Tribe, "scots", scots, "test", unchecked((int)0x5c075c07));
        Scots = scots;

        registry.Freeze();
    }

    public RegistryEntry Plank { get; }
    public RegistryEntry Stone { get; }
    public RegistryEntry StoneScots { get; }
    public RegistryEntry StoneBav { get; }
    public RegistryEntry Corn { get; }
    public RegistryEntry EgyptCorn { get; }
    public RegistryEntry Flour { get; }
    public RegistryEntry Bread { get; }
    public RegistryEntry FishScots { get; }
    public RegistryEntry SheepHam { get; }
    public RegistryEntry FoodScots { get; }
    public RegistryEntry CoalScots { get; }
    public RegistryEntry Helper { get; }
    public RegistryEntry Mutton { get; }

    public BuildingDef Woodcutter { get; }
    public BuildingDef Bakery { get; }
    public BuildingDef Farm { get; }
    public BuildingDef Mill { get; }
    public BuildingDef CoalMine { get; }
    public BuildingDef SheepBreeding { get; }
    public BuildingDef Tower { get; }
    public BuildingDef TwoFrameGoods { get; }
    public BuildingDef NoFrame { get; }
    public TribeDef Scots { get; }

    public static GoodDef Def(RegistryEntry good) => good.As<GoodDef>();

    public static Ref<GoodDef> R(RegistryEntry good) => Ref<GoodDef>.To(good);

    /// <summary>
    /// A list of <c>{good, amount}</c> pairs, as a definition's cost list is.
    /// </summary>
    public static GoodAmount[] List(params (RegistryEntry Good, int Amount)[] entries) =>
        entries.Select(e => new GoodAmount(R(e.Good), e.Amount)).ToArray();

    RegistryEntry Good(string key, uint id, GoodType type = GoodType.Ware) =>
        registry.Define(BaseKinds.Good, key, new GoodDef { Name = key, Type = type }, "test", unchecked((int)id));

    BuildingDef Building(string key, int id, Action<BuildingDef> fill)
    {
        var b = new BuildingDef { Name = key };
        fill(b);
        registry.Define(BaseKinds.Building, key, b, "test", id);
        return b;
    }
}
