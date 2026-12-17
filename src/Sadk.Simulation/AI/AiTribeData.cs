using Sadk.Engine.Content;

namespace Core.Game.AI;

/// <summary>
/// A tribe's lists and "first building with property X" answers as the computer players read them (ai-player.md §6), resolved
/// once per tribe from the registry (definitions are read-only after the data stage), so the hot paths do not walk the tribe's
/// lists through iterators on every use. Each value is the one the walk of <see cref="AiData"/> or <see cref="Economy.EconomyTribe"/>
/// gives, in the same script order (<c>tp_addBuilding</c>, <c>tp_addGood</c>).
/// </summary>
public sealed class AiTribeData
{
    readonly AiData data;
    readonly Dictionary<int, int[]> consumers = new();

    internal AiTribeData(AiData data, TribeDef tribe)
    {
        this.data = data;
        Tribe = tribe;
        var buildings = new List<BuildingDef>(tribe.Buildings.Count);
        foreach (var r in tribe.Buildings)
            if (r.Entry?.Definition is BuildingDef b) buildings.Add(b);
        Buildings = buildings.ToArray();
        var goods = new int[tribe.Goods.Count];
        for (int i = 0; i < goods.Length; i++) goods[i] = AiData.IdOf(tribe.Goods[i]);
        Goods = goods;
        foreach (var b in Buildings)
            if (b.Production.WorkingMode == BuildingWorkingMode.Farming)
            {
                FirstFarm = b;
                break;
            }
        PlantedGood = FirstFarm is null ? -1 : AiData.PlantedGood(FirstFarm);
        ConstructionInputs = AiData.ConstructionInputs(tribe);
    }

    public TribeDef Tribe { get; }

    /// <summary>
    /// The tribe's building types in script order (<see cref="AiData.BuildingsOf"/>).
    /// </summary>
    public IReadOnlyList<BuildingDef> Buildings { get; }

    /// <summary>
    /// The tribe's goods in script order as ids (<see cref="AiData.GoodsOf"/>).
    /// </summary>
    public IReadOnlyList<int> Goods { get; }

    /// <summary>
    /// The tribe's first farming building (working mode 2), null for none.
    /// </summary>
    public BuildingDef? FirstFarm { get; }

    /// <summary>
    /// The good <see cref="FirstFarm"/> plants (<c>AiTribe_GetPlantedResourceOfMode2Building</c> S 0059faf0), −1 for none.
    /// </summary>
    public int PlantedGood { get; }

    /// <summary>
    /// The inputs of the tribe's construction good (<see cref="AiData.ConstructionInputs"/>).
    /// </summary>
    public IReadOnlyList<int> ConstructionInputs { get; }

    /// <summary>
    /// The tribe's goods, in script order, that are not settlers and list <paramref name="good"/> among their inputs
    /// (<see cref="AiData.InputsOf(GoodDef)"/>), each once.
    /// </summary>
    public IReadOnlyList<int> ConsumersOf(int good)
    {
        if (consumers.TryGetValue(good, out var known)) return known;
        var list = new List<int>();
        foreach (int k in Goods)
        {
            if (data.Good(k) is not { } kd || kd.Type == GoodType.Settler) continue;
            foreach (var c in kd.Costs)
                if (AiData.IdOf(c.Good) == good)
                {
                    list.Add(k);
                    break;
                }
        }
        var array = list.ToArray();
        consumers[good] = array;
        return array;
    }
}
