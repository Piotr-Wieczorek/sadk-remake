using Core.Game.AI;
using Core.Game.Entities;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Transport;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

/// <summary>
/// The operations of the original's map-script functions that are more than one call into a system, once for both hosts: the Lua
/// tables (<see cref="LogicLibrary"/>, <see cref="MenuLibrary"/>), which read the arguments and keep the original's guards, and the
/// C# scripts' base class (<see cref="MapScript"/>). The arguments are valid here: active players, cells in the map.
/// </summary>
static class MapOperations
{
    static T? Sys<T>(World world) where T : SimSystem => world.TryGetSystem<T>(out var s) ? s : null;

    /// <summary>
    /// A doodad set on a cell (<c>logic.map_createDoodad</c> S 005ad880): <c>NDoodads::System::AddDoodadAtCell</c> S 00545150; a
    /// blocking type (property byte +0x48) then rebuilds the continents (<c>MapModifier::RebuildContinents</c> S 00672d80), refreshes the
    /// computer players and their resource map (S 00581960), invalidates the construction flags around the cell and removes a street
    /// through the cell, in this order.
    /// </summary>
    internal static void CreateDoodad(World world, RegistryEntry type, MapPos cell)
    {
        if (Sys<DoodadSystem>(world) is not { } doodads) return;
        doodads.AddAtCell(type, cell);
        if (type.Definition is not DoodadDef { Blocking: true } || Sys<MapSystem>(world) is not { } map) return;
        map.RebuildContinents();
        Sys<ComputerPlayerSystem>(world)?.RefreshPlayersAndResourceMap();
        world.MapBatch.InvalidateConstructionAround(cell, map.Width, map.Height);
        if (Sys<StreetNetSystem>(world) is { } net && map.ObjectAt(cell, CellLayer.Street) is { IsValid: true } street) net.RemoveStreet(street);
    }

    /// <summary>
    /// Every doodad of a type found at the cells around one taken away (<c>logic.map_removeDoodads</c> S 005af910:
    /// <c>FindDoodadAtCell(cell, 0)</c> S 00543dc0, <c>RemoveDoodad</c> S 00544480 along the spiral); when the last one removed is of a
    /// blocking type, the continents are rebuilt and the computer players refreshed once at the end. Unlike <see cref="CreateDoodad"/>
    /// it leaves the construction flags and the streets alone [known].
    /// </summary>
    internal static void RemoveDoodads(World world, int type, MapPos center, int radius)
    {
        if (Sys<DoodadSystem>(world) is not { } doodads || Sys<MapSystem>(world) is not { } map) return;
        Doodad? last = null;
        foreach (var c in HexGrid.Spiral(center, radius))
        {
            if (!map.InMap(c)) continue;
            if (doodads.FindAtCell(c, DoodadType.Landscape) is { } d && d.TypeId == type)
            {
                doodads.Remove(d, RemoveReason.Removed);
                last = d;
            }
        }
        if (last?.Definition is not { Blocking: true }) return;
        map.RebuildContinents();
        Sys<ComputerPlayerSystem>(world)?.RefreshPlayersAndResourceMap();
    }

    /// <summary>
    /// The cells of the spiral with a doodad of the type, in spiral order (<c>logic.map_forEachDoodad</c> S 005b1290).
    /// </summary>
    internal static List<MapPos> DoodadCells(World world, int type, MapPos center, int radius) =>
        Sys<DoodadSystem>(world) is { } doodads && Sys<MapSystem>(world) is { } map
            ? HexGrid.Spiral(center, radius).Where(c => map.InMap(c) && doodads.FindAtCell(c, DoodadType.Landscape) is { } d && d.TypeId == type).ToList()
            : new List<MapPos>();

    /// <summary>
    /// The deposits in the rectangle of two corners killed, x outer and y inner (<c>logic.map_killDeposits</c> S 005afc80): each that is
    /// not already being removed (<c>depletedTicks</c> +0x50 is 0) and is of the type, −1 for any (<c>KillDepositAt</c> S 00540e60).
    /// </summary>
    internal static void KillDeposits(World world, MapPos corner, MapPos opposite, int type)
    {
        if (Sys<ResourceSystem>(world) is not { } resources) return;
        foreach (var c in Rectangle(corner, opposite))
            if (resources.DepositAt(c) is { DepletedTicks: 0 } d && (type == -1 || type == d.TypeId)) resources.KillDepositAt(c);
    }

    /// <summary>
    /// The cells of the bounding rectangle of two corners, x outer and y inner, ascending: the order of the original's rectangle
    /// functions.
    /// </summary>
    internal static IEnumerable<MapPos> Rectangle(MapPos corner, MapPos opposite)
    {
        int x1 = Math.Max(corner.X, opposite.X), y0 = Math.Min(corner.Y, opposite.Y), y1 = Math.Max(corner.Y, opposite.Y);
        for (int x = Math.Min(corner.X, opposite.X); x <= x1; x++)
            for (int y = y0; y <= y1; y++)
                yield return new MapPos(x, y);
    }

    /// <summary>
    /// Units of a good out of the player's stores (<c>logic.pl_removeResource</c> S 005b05d0): the village's depot list (+0x20) in
    /// order, finished buildings of the player only, <c>min(remaining, count)</c> from each until nothing remains or the list ends.
    /// The units taken.
    /// </summary>
    internal static int RemoveGoods(World world, int player, RegistryEntry good, int amount)
    {
        if (Sys<VillageSystem>(world) is not { } village) return 0;
        int remaining = amount;
        foreach (var b in village.DepotBuildings.ToArray())
        {
            if (remaining < 1) break;
            if (!b.Finished || b.Owner != player) continue;
            int n = Math.Min(remaining, b.OutputStock.GetCount(good));
            b.OutputStock.RemoveEntry(good, n);
            remaining -= n;
        }
        return amount - Math.Max(0, remaining);
    }

    /// <summary>
    /// The target building of the first fight against the player whose target still stands (<c>FightList::GetPositionUnderAttack</c>
    /// S 005739a0).
    /// </summary>
    internal static Building? UnderAttack(World world, int player)
    {
        if (Sys<MilitarySystem>(world) is not { } military || Sys<VillageSystem>(world) is not { } village) return null;
        foreach (var f in military.Fights)
            if (f.DefenderPlayer == player && f.Target.IsValid && village.ById(f.Target) is { } target) return target;
        return null;
    }

    /// <summary>
    /// Whether a sacrifice of the definition runs for the player at a building on the continent (<c>logic.pl_sacrificeStartedOnContinent</c>
    /// S 005b0430).
    /// </summary>
    internal static bool SacrificeRunsOn(World world, int player, int sacrifice, int continent)
    {
        if (Sys<MapSystem>(world) is not { } map || Sys<SacrificeSystem>(world) is not { } sacrifices) return false;
        var village = Sys<VillageSystem>(world);
        foreach (var s in sacrifices.PlayerData(player).Sacrifices)
            if (s.DefinitionId == sacrifice && village?.ById(s.Building) is { } b && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent) return true;
        return false;
    }

    /// <summary>
    /// Whether the player has a building with a running territory on the continent (<c>GameQuery_IsMilitaryBuildingOnContinent</c>
    /// S 00534000: the village's <c>territoryBuilding</c> list, the updater's byte <c>+0xc4 +8</c>).
    /// </summary>
    internal static bool MilitaryBuildingOn(World world, int player, int continent) =>
        Sys<MapSystem>(world) is { } map && Sys<VillageSystem>(world) is { } village
        && village.TerritoryBuildings.Any(b => b.Owner == player && b.TerritoryActive && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent);

    /// <summary>
    /// Whether the player has a finished sacrifice building on the continent (<c>logic.vi_isSacrificeBuildingAtContinent</c> S 005b0970).
    /// </summary>
    internal static bool SacrificeBuildingOn(World world, int player, int continent) =>
        Sys<MapSystem>(world) is { } map && Sys<VillageSystem>(world) is { } village
        && village.SacrificeBuildings.Any(b => b.Owner == player && b.Finished && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent);

    /// <summary>
    /// <c>!Player orders sacrifice</c> with the player's name and <c>!Sacrifice ordered</c> with the sacrifice's, each to every active
    /// player but that one (<c>logic.pl_sendOrderSacrificeMessage</c> S 005b1000, <c>PlayerMessages_SendToAllExcept</c> S 005c0120).
    /// </summary>
    internal static void SendToAllExcept(World world, int player, string key, string argument)
    {
        if (Sys<PlayerTable>(world) is not { } table) return;
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (i != player && table[i].Active)
                world.Emit(new MessagePosted(i, key, LogicLibrary.SacrificeMessageType, MapPos.None) { Args = new[] { argument } });
    }

    /// <summary>
    /// Everything of one player handed to another (<c>logic.pl_changePlayer</c> S 005ad4e0 → <c>NLogic::System::TransferPlayerAssets</c>
    /// S 00529040), inside one map-update batch: the cells of <paramref name="from"/>'s flags without a building or whose building is
    /// under construction, and the paths of its streets that are not water streets (type 2), are remembered; the buildings transferred
    /// (<see cref="VillageSystem.TransferAllBuildingsOfPlayer"/>); the settlers removed (<c>RemoveSettlersOfPlayer</c> S 00654bd0: the
    /// six kind vectors in order, each in vector order); the flags removed, last to first; the remembered flags placed for
    /// <paramref name="to"/> (<c>Logic_PlaceFlag</c>) and the remembered streets built for it as land streets, each with a carrier on
    /// it (<c>NNet::Street::SpawnCarrier</c> S 00668be0); the ships transferred (<see cref="NavySystem.TransferShipsOfPlayer"/>).
    /// [deviation: crash] S 00668be0: the original's <c>SpawnCarrier</c> on a street that could not be built would dereference null; here
    /// that street is skipped.
    /// </summary>
    internal static void TransferAssets(World world, int from, int to)
    {
        var village = Sys<VillageSystem>(world);
        var net = Sys<StreetNetSystem>(world);
        var settlers = Sys<SettlerSystem>(world);
        world.MapBatch.Begin();
        var flagCells = new List<MapPos>();
        var streetPaths = new List<List<MapPos>>();
        if (net is not null)
        {
            foreach (var f in net.FlagsOf(from))
                if (!f.Building.IsValid || village?.ById(f.Building) is not { } fb || fb.UnderConstruction) flagCells.Add(f.Cell);
            foreach (var s in net.Streets(from))
                if (s.StreetType != StreetType.Water) streetPaths.Add(s.Path.ToList());
        }
        village?.TransferAllBuildingsOfPlayer(from, to);
        if (settlers is not null)
            for (var kind = SettlerType.Worker; kind <= SettlerType.Npc; kind++)
                foreach (var s in settlers.Of(kind).Where(s => s.Owner == from).ToArray())
                    settlers.RemoveSettler(s);
        if (net is not null)
        {
            while (net.FlagsOf(from) is { Count: > 0 } flags)
                if (net.RemoveFlag(flags[^1].Id) < 0) break;
            foreach (var cell in flagCells) net.LogicPlaceFlag(to, cell);
            foreach (var path in streetPaths)
                if (net.BuildStreet(to, path, StreetType.Land) is { } street) SpawnStreetCarrier(world, net, street);
        }
        Sys<NavySystem>(world)?.TransferShipsOfPlayer(from, to);
        world.MapBatch.End();
    }

    /// <summary>
    /// <c>NNet::Street::SpawnCarrier</c> S 00668be0: a carrier of the street-carrier good (<c>good_helper</c>,
    /// <see cref="GoodRulesDef.StreetCarrier"/>) created for the street's owner on its middle cell
    /// (<c>NSettlers::System::CreateCarrier</c>), linked to the first slot (<c>StreetLink_LinkCarrierSlot78</c>) and set waiting
    /// for a package (<c>Carrier::StartWaitForPackage</c>), with no walk.
    /// </summary>
    static void SpawnStreetCarrier(World world, StreetNetSystem net, Street street)
    {
        if (world.Registry is not { } registry || Sys<SettlerSystem>(world) is not { } settlers || Sys<TransportSystem>(world) is not { } transport) return;
        var good = registry.Entries(BaseKinds.Good).FirstOrDefault(e => GoodRulesDef.Of(e)?.StreetCarrier == true);
        if (good is null || settlers.CreateSettler(street.Owner, street.Mid, good, false) is not Carrier carrier) return;
        net.LinkCarrier(street, carrier.Id, 1);
        carrier.SetStateAndStartMovie(transport.MoviesOf(carrier).WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// A building placed without a placement test and completed at once, without a worker and a garrison (<c>menu.createBuilding</c>
    /// S 005d9a30: <c>NVillage::System::PlaceBuilding</c>, <c>Construction::Complete</c>); null where the placement fails.
    /// </summary>
    internal static Building? CreateBuilding(World world, Player owner, RegistryEntry type, MapPos cell)
    {
        if (Sys<VillageSystem>(world) is not { } village || village.PlaceBuilding(owner, type, cell) is not { } b) return null;
        village.CompleteFromScript(b);
        return b;
    }

    /// <summary>
    /// The territory radius a manned building of a script claims before it is placed, and the soldiers it gets
    /// (<c>menu.createBuildingWithSettler</c> S 005d9ac0).
    /// </summary>
    internal const int TerritoryRadius = 4, Soldiers = 3;

    /// <summary>
    /// A building with the people in it (<c>menu.createBuildingWithSettler</c> S 005d9ac0): for a type with <c>territoryBuilding</c>
    /// (+0xf5) first a territory source of radius 4 at the cell without notification (<c>MapModifier::AddTerritorySource(cell, 4,
    /// player, 0)</c>); then placed, and only when that gave a building: completed; for a type without <c>territoryBuilding</c> its
    /// worker spawned inside (<see cref="VillageSystem.SpawnWorker"/>), else three soldiers created on the cell and linked to the
    /// garrison (<c>NSettlers::System::CreateSoldier</c> S 00656310, <c>VillageLink_LinkSoldier</c>); then the territory updater activated
    /// (<c>TerritoryUpdater::Activate</c> S 00565350). [known] The soldiers stay in state 1 (ready, nothing started): S 005d9ac0 sets
    /// no state, <c>Soldier::ctor</c> S 00658420 calls <c>Settler::ctor</c> S 00656c20 with leaveBuilding 0 (state 1) and
    /// <c>VillageLink_LinkSoldier</c> S 0053c4c0 only links; only the military's own <c>Soldiers::SpawnSoldier</c> S 00566440 calls
    /// <c>SetStateInBuilding</c> S 00658770 (0x0c).
    /// </summary>
    /// <param name="world">the match</param>
    /// <param name="owner">the owner</param>
    /// <param name="type">the building type</param>
    /// <param name="cell">its cell</param>
    /// <param name="soldier">the garrison's soldier good, asked only when the building has one</param>
    internal static Building? CreateMannedBuilding(World world, Player owner, RegistryEntry type, MapPos cell, Func<RegistryEntry> soldier)
    {
        bool territory = type.Definition is BuildingDef { Military.TerritoryBuilding: true };
        if (territory) Sys<MapSystem>(world)?.AddTerritorySource(cell, TerritoryRadius, owner.Index, false);
        if (CreateBuilding(world, owner, type, cell) is not { } b) return null;
        var village = Sys<VillageSystem>(world)!;
        if (!territory) village.SpawnWorker(b);
        else if (Sys<SettlerSystem>(world) is { } settlers && Sys<MilitarySystem>(world) is { } military)
            for (int i = 0; i < Soldiers; i++)
                if (settlers.CreateSettler(owner.Index, cell, soldier(), false) is Soldier made) military.Garrisons.LinkSoldier(b, made);
        village.ActivateTerritoryFromScript(b);
        return b;
    }

    /// <summary>
    /// A land street from the player's flag on one cell to another (<c>menu.createStreet</c> S 005dada0): a street planner of its own
    /// (<c>StreetPlanner::Start</c>), <c>BuildStreet</c> at the first cell, <c>ExtendTo</c> the second (the street search, no random
    /// draw), the path taken out (which cancels the planner's street), then <c>NNet::System::BuildStreet(player, path, land)</c>,
    /// which builds nothing for a path that does not end on a flag or a possible split.
    /// </summary>
    internal static Street? CreateStreet(World world, int player, MapPos from, MapPos to)
    {
        if (Sys<StreetNetSystem>(world) is not { } net) return null;
        var planner = new StreetPlanner(net, player);
        planner.BuildStreet(from, StreetType.Land);
        planner.ExtendTo(to);
        var street = net.BuildStreet(player, planner.TakePath(), StreetType.Land);
        planner.Cancel();
        return street;
    }
}
