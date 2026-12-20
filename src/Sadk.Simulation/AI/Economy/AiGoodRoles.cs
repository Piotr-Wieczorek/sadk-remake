using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Core.Game.AI.Economy;

/// <summary>
/// The goods the computer player's economy rules name by a <b>literal good id</b> in the original's code (ai-player.md §3.2,
/// §3.9). The remake keeps no such special cases: each comparison is a role flag on the good, attached by core.game's data
/// stage (<see cref="AttachOriginalRoles"/>), so a mod can give a role to another good or take it away.
/// <list type="bullet">
/// <item><see cref="Timber"/>: <c>wood</c> 0xcd6ec133 in <c>AiTribe_FindMode1ProducerOfResourceCD6EC133</c> S 0059f9d0
/// (CellClearing's woodcutter), <c>AiTribe_FindBuildingPlantingResourceCD6EC133</c> S 0059f6f0 (the forester) and
/// <c>DestructionSystem::CanDemolishBuilding</c> S 0058dae0 (the last woodcutter of a cell with a forester stays).</item>
/// <item><see cref="Stone"/>: <c>stone</c> 0x55e952d3 in <c>AiTribe_FindMode1ProducerOfResource55E952D3</c> S 0059fa60
/// (CellClearing's stone gatherer) and <c>FoodArrangement::Activate</c> S 0058cc60 (the stone mine).</item>
/// <item><see cref="Fish"/>: <c>fish</c> 0x4012e5a3 in <c>AiTribe_FindMode3ProducerOfResource4012E5A3</c> S 0059fb80
/// (ProductionControl's controllable fisher product).</item>
/// <item><see cref="Ship"/>: <c>ship</c> 0x1d66b4ae in <c>ShipConstruction::Update</c> S 005a5d00 and its order callback
/// S 005a59d0 (the CellFull mark and the free-production test).</item>
/// </list>
/// <para>
/// The roles go by name (<see cref="AiRoleNames"/>, <see cref="Has"/>): the four of the original as their flags, a mod's own
/// in <see cref="Names"/>.
/// </para>
/// </summary>
public sealed class AiGoodRolesDef : AttachedSection
{
    bool timber, stone, fish, ship;

    /// <summary>
    /// A mod's own roles of the good, by name, beside the original's four flags (empty in the base game).
    /// </summary>
    [ModApi(Since = "0.4")]
    [OmitWhenEmpty]
    public DefList<string> Names { get; } = new();

    /// <summary>
    /// The good has the role: one of the original's four (<see cref="AiRoleNames.Timber"/>, <see cref="AiRoleNames.Stone"/>,
    /// <see cref="AiRoleNames.Fish"/>, <see cref="AiRoleNames.Ship"/>) by its flag, any other name by <see cref="Names"/>.
    /// </summary>
    [ModApi(Since = "0.4")]
    public bool Has(string role) => role switch
    {
        AiRoleNames.Timber => Timber,
        AiRoleNames.Stone => Stone,
        AiRoleNames.Fish => Fish,
        AiRoleNames.Ship => Ship,
        _ => Names.Contains(role),
    };

    /// <summary>
    /// The resource the AI's woodcutters gather and its foresters plant.
    /// </summary>
    public bool Timber { get => timber; set => Set(ref timber, value); }

    /// <summary>
    /// The resource of the AI's stone gatherers and stone mine.
    /// </summary>
    public bool Stone { get => stone; set => Set(ref stone, value); }

    /// <summary>
    /// The resource whose working-mode-3 producer's product the production control may switch.
    /// </summary>
    public bool Fish { get => fish; set => Set(ref fish, value); }

    /// <summary>
    /// The good a shipyard produces, as the ship construction counts it.
    /// </summary>
    public bool Ship { get => ship; set => Set(ref ship, value); }

    /// <summary>
    /// The roles of a good; null when the data stage attached none.
    /// </summary>
    public static AiGoodRolesDef? Of(GoodDef? good) => good is not null && good.TryGet<AiGoodRolesDef>(out var roles) ? roles : null;

    /// <summary>
    /// The goods the original's AI code names by a literal id, with the role each comparison stands for (addresses in the
    /// class remarks). Executable constants, not data: the property scripts only create the goods.
    /// </summary>
    static readonly (int Id, Action<AiGoodRolesDef> Set)[] OriginalRoles =
    {
        (unchecked((int)0xcd6ec133), r => r.Timber = true), // wood, S 0059f9d0, S 0059f6f0, S 0058dae0
        (0x55e952d3, r => r.Stone = true),                  // stone, S 0059fa60, S 0058cc60
        (0x4012e5a3, r => r.Fish = true),                   // fish, S 0059fb80
        (0x1d66b4ae, r => r.Ship = true),                   // ship, S 005a5d00, S 005a59d0
    };

    /// <summary>
    /// Attaches the original's roles to the goods its AI code names (<see cref="OriginalRoles"/>) after the property scripts
    /// created them: one section per good, added to an existing one. The ids the scripts did not create are returned for
    /// the log.
    /// </summary>
    public static List<int> AttachOriginalRoles(Registry registry)
    {
        var missing = new List<int>();
        foreach (var (id, set) in OriginalRoles)
        {
            if (!registry.TryGetById(BaseKinds.Good, id, out var entry) || entry.Definition is not GoodDef good)
            {
                missing.Add(id);
                continue;
            }
            var roles = Of(good);
            if (roles is null) good.Add(roles = new AiGoodRolesDef());
            set(roles);
        }
        return missing;
    }
}

/// <summary>
/// The tribe lookups of the economy modules (ai-player.md §6.4): each walks the tribe's building list in script order
/// (<c>tp_addBuilding</c>, TribeProperty +0x40) and answers the first match's original id, −1 for none.
/// </summary>
public static class EconomyTribe
{
    /// <summary>
    /// The good's role section through the registry (null without one).
    /// </summary>
    public static AiGoodRolesDef? Roles(AiData data, int good) => AiGoodRolesDef.Of(data.Good(good));

    /// <summary>
    /// The good has the role (<see cref="AiGoodRolesDef.Has"/>); false for a good without roles or none (−1).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static bool HasRole(AiData data, int good, string role) => Roles(data, good)?.Has(role) == true;

    /// <summary>
    /// The first tribe building (script order) with the building role (<see cref="AiData.HasRole"/>, <c>ai.buildingRole</c>), −1
    /// for none: the finders S 0059f580 (<see cref="AiRoleNames.Shipyard"/>), S 0059f940 (<see cref="AiRoleNames.PlainDepot"/>),
    /// S 0059f5f0 (<see cref="AiRoleNames.Hunter"/>).
    /// </summary>
    [ModApi(Since = "0.4")]
    public static int FindBuildingWithRole(AiData data, TribeDef tribe, string role)
    {
        foreach (var b in AiData.BuildingsOf(tribe))
            if (data.HasRole(b, role)) return AiData.IdOf(b);
        return -1;
    }

    /// <summary>
    /// <c>GoodProperty.miningGood</c> (+0xbc, <c>gp_setMiningGood</c>) of a good, −1 without one.
    /// </summary>
    public static int MiningGood(AiData data, int good) => AiData.IdOf(data.Good(good)?.MiningGood);

    /// <summary>
    /// <c>AiTribe_FindMode1ProducerOfResource…</c> S 0059f9d0 / S 0059fa60 and <c>…Mode3…</c> S 0059fb80: the first tribe
    /// building with the building role (<see cref="AiRoleNames.Gatherer"/>: a slot-0 product and working mode 1;
    /// <see cref="AiRoleNames.Fisher"/>: working mode 3) whose slot-0 product's mining good has the good role.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static int FindProducerOfResource(AiData data, TribeDef tribe, string buildingRole, string resourceRole)
    {
        foreach (var b in AiData.BuildingsOf(tribe))
        {
            if (!data.HasRole(b, buildingRole) || !AiData.HasProduct(b, 0)) continue;
            if (HasRole(data, MiningGood(data, AiData.Product(b, 0).Good), resourceRole)) return AiData.IdOf(b);
        }
        return -1;
    }

    /// <summary>
    /// <c>AiTribe_FindBuildingPlantingResourceCD6EC133</c> S 0059f6f0: the first tribe building with the
    /// <see cref="AiRoleNames.Planter"/> role whose planting deposit's good (<c>BuildingProperty</c> +0xd4 →
    /// <c>DepositProperty</c> +0x3c) has the good role.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static int FindPlanterOf(AiData data, TribeDef tribe, string resourceRole)
    {
        foreach (var b in AiData.BuildingsOf(tribe))
            if (data.HasRole(b, AiRoleNames.Planter) && HasRole(data, AiData.PlantedGood(b), resourceRole)) return AiData.IdOf(b);
        return -1;
    }

    /// <summary>
    /// <c>AiTribe_GetGoodOfWorkingMode9Building</c> S 0059f670 (ai-player.md §3.15) [known]: the first tribe building (tribe
    /// building-id order) with the <see cref="AiRoleNames.Sacrifice"/> role (working mode 9) returns its slot-0 good id
    /// (<c>GetGoods</c> S 00552f30, no amount test; −1 = empty slot), −1 without such a building.
    /// </summary>
    public static int SacrificeGood(AiData data, TribeDef tribe) =>
        AiData.BuildingsOf(tribe).FirstOrDefault(b => data.HasRole(b, AiRoleNames.Sacrifice)) is { } s ? AiData.Product(s, 0).Good : -1;

    /// <summary>
    /// <c>AiTribe_FindMode6Size8BuildingForResource(resource)</c> S 0059f850: among the tribe's mines (the
    /// <see cref="AiRoleNames.Mine"/> role, <c>size</c> 8, and working mode 6) the first whose slot-0 product's mining good is
    /// the resource; failing that the first whose slot-0 product is the resource; −1 otherwise. <paramref name="isResource"/>
    /// tests a good id.
    /// </summary>
    public static int FindMine(AiData data, TribeDef tribe, Func<int, bool> isResource)
    {
        var mines = AiData.BuildingsOf(tribe).Where(b => data.HasRole(b, AiRoleNames.Mine) && b.Production.WorkingMode == BuildingWorkingMode.Producing).ToList();
        foreach (var b in mines)
            if (isResource(MiningGood(data, AiData.Product(b, 0).Good))) return AiData.IdOf(b);
        foreach (var b in mines)
            if (isResource(AiData.Product(b, 0).Good)) return AiData.IdOf(b);
        return -1;
    }

    /// <summary>
    /// The first good of the registry (ascending original id) with the role, −1 for none: the id the original names literally.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static int FirstGoodWithRole(Registry? registry, string role)
    {
        if (registry is null || !registry.TryGetKind(BaseKinds.Good, out _)) return -1;
        foreach (var e in registry.EntriesById(BaseKinds.Good))
            if (AiGoodRolesDef.Of(e.Definition as GoodDef) is { } r && r.Has(role)) return e.Id;
        return -1;
    }
}
