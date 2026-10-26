using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Military;
using Core.Game.Navy;
using Core.Game.Net;
using Core.Game.Sacrifices;
using Core.Game.Settlers;
using Core.Game.Statistics;
using Core.Game.Transport;
using Core.Game.Victory;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Lua;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game.MapScript;

// logic.pl_* (lua-runtime.md §3.6 "Players"; docs/remake/lua.md §5.2), read in Ghidra 2026-10-16 where the doc leaves a gap:
// the bindings at S 005acb50..S 005b1000, the fight-list queries S 005738c0 / S 00573930 / S 005739a0, the productivity mean
// S 00533160, TransferPlayerAssets S 00529040 with RemoveSettlersOfPlayer S 00654bd0 and Street::SpawnCarrier S 00668be0.
public sealed partial class LogicLibrary
{
    /// <summary>
    /// The player argument at <paramref name="i"/> when it passes the player guard (<c>(unsigned) p &lt; 8</c> and active).
    /// </summary>
    static Player? ActivePlayer(LuaArgs a, int i = 0)
    {
        int p = a.Int(i);
        return ValidPlayer(p) ? Sys<PlayerTable>()![p] : null;
    }

    /// <summary>
    /// A good (or any property of the good table) by its original id; null when the registry has none.
    /// </summary>
    static RegistryEntry? Good(int id) =>
        World.Registry is { } r && r.TryGetById(BaseKinds.Good, id, out var e) ? e : null;

    /// <summary>
    /// <c>NVillage::System::FindCompletedBuildingOfPlayerInList20</c> S 00558730: the first finished building of the player in the
    /// village's depot list (+0x20), list order; null when there is none (<see cref="VillageSystem.FirstFinishedDepot"/>).
    /// </summary>
    internal static Building? FirstFinishedDepot(int player) => Sys<VillageSystem>()?.FirstFinishedDepot(player);

    // ---- stocks and counts (caches the player's update refreshes, lua.md §5.2 "Q/cache")

    /// <summary>
    /// <c>logic.pl_getGoodAmount(p, good)</c> S 005ad590: the count in the player's stock cache (<c>Player.pStock</c>, the goods
    /// in its stores, recounted in phase 0 of the player's update).
    /// </summary>
    [LuaFunction("pl_getGoodAmount", Class = BindingClass.QueryCached)]
    public LuaResult GetGoodAmount(LuaArgs a) => ActivePlayer(a) is { } p ? LuaResult.Of(p.Stock.CountOf(a.Int(1))) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getMobileGoodAmount(p, good)</c> S 005ad630: the count in the mobile stock cache (<c>Player.pMobileStock</c>:
    /// packages, second carriers, soldiers).
    /// </summary>
    [LuaFunction("pl_getMobileGoodAmount", Class = BindingClass.QueryCached)]
    public LuaResult GetMobileGoodAmount(LuaArgs a) =>
        ActivePlayer(a) is { } p ? LuaResult.Of(p.MobileStock.CountOf(a.Int(1))) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getBuildingCount(p, type)</c> S 005ad260: the finished buildings of the type from the count cache
    /// (<c>Player::GetBuildingCount</c> S 005bf860); <c>type == −1</c> sums every type (<c>Player::SumBuildingCountA</c>).
    /// </summary>
    [LuaFunction("pl_getBuildingCount", Class = BindingClass.QueryCached)]
    public LuaResult GetBuildingCount(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p) return LuaResult.None;
        int type = a.Int(1);
        if (type == -1) return LuaResult.Of(p.BuildingCounts.Values.Sum(c => c.Finished));
        return LuaResult.Of(p.BuildingCounts.TryGetValue(type, out var n) ? n.Finished : 0);
    }

    /// <summary>
    /// <c>logic.pl_getConstructionCount(p, type)</c> S 005ad1b0: the buildings of the type under construction from the same
    /// cache; <c>−1</c> sums every type.
    /// </summary>
    [LuaFunction("pl_getConstructionCount", Class = BindingClass.QueryCached)]
    public LuaResult GetConstructionCount(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p) return LuaResult.None;
        int type = a.Int(1);
        if (type == -1) return LuaResult.Of(p.BuildingCounts.Values.Sum(c => c.Unfinished));
        return LuaResult.Of(p.BuildingCounts.TryGetValue(type, out var n) ? n.Unfinished : 0);
    }

    /// <summary>
    /// <c>logic.pl_getStreetCount(p)</c> S 005af8a0: the entries of the street net's street vector of the player (only
    /// <c>p &lt; 8</c> is tested); 0 when it is empty.
    /// </summary>
    [LuaFunction("pl_getStreetCount", Class = BindingClass.Query)]
    public LuaResult GetStreetCount(LuaArgs a)
    {
        int p = a.Int(0);
        if (!IsSlot(p)) return LuaResult.None;
        return LuaResult.Of(Sys<StreetNetSystem>() is { } net ? net.Streets(p).Count : 0);
    }

    // ---- statistics

    /// <summary>
    /// <c>logic.pl_getRegionSize(p)</c> S 005ad310: <c>PlayerStatistics.regionSize</c>.
    /// </summary>
    [LuaFunction("pl_getRegionSize", Class = BindingClass.QueryCached)]
    public LuaResult GetRegionSize(LuaArgs a) =>
        ActivePlayer(a) is { } p ? LuaResult.Of(Sys<StatisticsSystem>() is { } s ? s[p.Index].RegionSize : 0) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getMilitaryStrength(p)</c> S 005ad120: the latest sample of statistics series 4
    /// (<c>PlayerStatistics::GetLatestValue(4)</c> S 0053ad50; 0 while empty).
    /// </summary>
    [LuaFunction("pl_getMilitaryStrength", Class = BindingClass.QueryCached)]
    public LuaResult GetMilitaryStrength(LuaArgs a) =>
        ActivePlayer(a) is { } p ? LuaResult.Of(Sys<StatisticsSystem>() is { } s ? s[p.Index].LatestValue(4) : 0) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getProducedGoodCount(p, good)</c> S 005b0e80 (only <c>p &lt; 8</c> tested): the last element of the good's
    /// cumulative history (<c>PlayerStatistics::GetGoodHistory</c> S 0053adc0). The original reads <c>back()</c> with checked
    /// iterators and no empty test, so a good without a history (outside the tribe's goods and jobs, or before the statistics'
    /// activation at tick 0) ends the process; here it is a Lua error (lua.md §2.7).
    /// </summary>
    [LuaFunction("pl_getProducedGoodCount", Class = BindingClass.Query)]
    public LuaResult GetProducedGoodCount(LuaArgs a)
    {
        int p = a.Int(0);
        if (!IsSlot(p)) return LuaResult.None;
        int id = a.Int(1);
        var history = Good(id) is { } good && Sys<StatisticsSystem>() is { } s ? s[p].History(good) : null;
        if (history is not { Count: > 0 })
            throw new LuaBindingException($"player {p} has no production history of the good {(uint)id:x8} (the original ends the process)");
        return LuaResult.Of(history[^1]);
    }

    /// <summary>
    /// <c>logic.pl_getBuildingProductivity(p, type)</c> S 005ad3a0 over <c>GameQueryHelper::GetAverageBuildingProductivity</c>
    /// S 00533160: the productivity table in ascending building id; every entry whose building exists, is of the type, belongs to
    /// the player and is finished adds its value (float32 sum) and counts one (float32); the result <c>(sum / count) · 100</c> in
    /// float32, 0 when none counted, truncated to an integer (<c>__ftol2_sse</c>).
    /// </summary>
    [LuaFunction("pl_getBuildingProductivity", Class = BindingClass.Query)]
    public LuaResult GetBuildingProductivity(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p) return LuaResult.None;
        int type = a.Int(1);
        float count = 0f, percent = 0f;
        if (Sys<StatisticsSystem>() is { } statistics && Sys<VillageSystem>() is { } village)
            foreach (ulong id in statistics.Productivity.Buildings.ToArray())
            {
                var b = village.ById(new EntityId(unchecked((long)id)));
                if (b is null || b.TypeId != type || b.Owner != p.Index || !b.Finished) continue;
                statistics.Productivity.TryGet(id, out float value);
                count += 1f;
                percent += value;
            }
        if (count != 0f) percent = percent / count * 100f;
        return LuaResult.Of((int)percent);
    }

    // ---- relations

    /// <summary>
    /// <c>logic.pl_hasCastle(p)</c> S 005acdf0: the village's depot list holds a building of the player, finished or not, whose
    /// type is a headquarters type (depot, casern and territory building; <c>FindPlayerBuildingWithDefFlags</c> S 005579a0,
    /// <see cref="VictorySystem.FindHeadquarters"/>).
    /// </summary>
    [LuaFunction("pl_hasCastle", Class = BindingClass.Query)]
    public LuaResult HasCastle(LuaArgs a) =>
        ActivePlayer(a) is { } p ? LuaResult.Of(Sys<VictorySystem>()?.FindHeadquarters(p.Index) is not null) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_hasReachedPlayer(p, q)</c>: <c>Player.reached[q]</c>; player guard on <c>p</c>, <c>q &lt; 8</c>.
    /// </summary>
    [LuaFunction("pl_hasReachedPlayer", Class = BindingClass.Query)]
    public LuaResult HasReachedPlayer(LuaArgs a) =>
        ActivePlayer(a) is { } p && IsSlot(a.Int(1)) ? LuaResult.Of(p.HasReached(a.Int(1))) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getReachedPlayerPosition(p, q)</c> S 005acb50: <c>Player.reachedPos[q]</c> as <c>x, y</c>; nothing when
    /// <c>reached[q]</c> is 0.
    /// </summary>
    [LuaFunction("pl_getReachedPlayerPosition", Class = BindingClass.Query)]
    public LuaResult GetReachedPlayerPosition(LuaArgs a)
    {
        int q = a.Int(1);
        if (ActivePlayer(a) is not { } p || !IsSlot(q) || !p.HasReached(q)) return LuaResult.None;
        return Position(p.ReachedAt(q));
    }

    /// <summary>
    /// <c>logic.pl_isPlayerSpotted(p, q)</c>: <c>Player.spotted[q]</c>.
    /// </summary>
    [LuaFunction("pl_isPlayerSpotted", Class = BindingClass.Query)]
    public LuaResult IsPlayerSpotted(LuaArgs a) =>
        ActivePlayer(a) is { } p && IsSlot(a.Int(1)) ? LuaResult.Of(p.HasSpotted(a.Int(1))) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getTribe(p)</c> S 005acd50: the tribe's original id.
    /// </summary>
    [LuaFunction("pl_getTribe", Class = BindingClass.Query)]
    public LuaResult GetTribe(LuaArgs a) => ActivePlayer(a) is { } p ? LuaResult.Of(p.TribeId) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_isAttacking(p, q)</c> S 005acf80 over <c>FightList::IsPlayerAttackingPlayer</c> S 005738c0: a fight, in creation
    /// order, whose attacker (+0x18) is <c>p</c> and whose attacked player (+0x1c) is <c>q</c>.
    /// </summary>
    [LuaFunction("pl_isAttacking", Class = BindingClass.Query)]
    public LuaResult IsAttacking(LuaArgs a)
    {
        int q = a.Int(1);
        if (ActivePlayer(a) is not { } p || !IsSlot(q)) return LuaResult.None;
        return LuaResult.Of(Sys<MilitarySystem>() is { } m && m.Fights.Any(f => f.AttackerPlayer == p.Index && f.DefenderPlayer == q));
    }

    /// <summary>
    /// <c>logic.pl_isUnderAttack(p)</c> S 005ace70 over <c>FightList::IsPlayerUnderAttack</c> S 00573930: a fight whose attacked
    /// player is <c>p</c>.
    /// </summary>
    [LuaFunction("pl_isUnderAttack", Class = BindingClass.Query)]
    public LuaResult IsUnderAttack(LuaArgs a) =>
        ActivePlayer(a) is { } p ? LuaResult.Of(Sys<MilitarySystem>() is { } m && m.Fights.Any(f => f.DefenderPlayer == p.Index)) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_getPositionUnderAttack(p)</c> S 005acef0 over <c>FightList::GetPositionUnderAttack</c> S 005739a0: the anchor
    /// cell (<c>Building+0x20</c>) of the target building of the first fight against <c>p</c> whose target reference is valid;
    /// nothing when there is none (the invalid cursor's x is −1).
    /// </summary>
    [LuaFunction("pl_getPositionUnderAttack", Class = BindingClass.Query)]
    public LuaResult GetPositionUnderAttack(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p || Sys<MilitarySystem>() is not { } m) return LuaResult.None;
        var village = Sys<VillageSystem>();
        foreach (var f in m.Fights)
            if (f.DefenderPlayer == p.Index && f.Target.IsValid && village?.ById(f.Target) is { } target)
                return Position(target.Cell);
        return LuaResult.None;
    }

    // ---- sacrifices (quests-sacrifices-stats.md §3.2.12)

    /// <summary>
    /// <c>logic.pl_getSacrificeState(p, sacrifice)</c> S 005b0210: the delivered fraction of the first finished sacrifice building
    /// of the player in the ordered state with that definition (<see cref="SacrificeSystem.OrderProgress"/>), as a float; nothing
    /// when there is none.
    /// </summary>
    [LuaFunction("pl_getSacrificeState", Class = BindingClass.Query)]
    public LuaResult GetSacrificeState(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p) return LuaResult.None;
        return Sys<SacrificeSystem>()?.OrderProgress(p.Index, a.Int(1)) is { } progress ? LuaResult.Of(progress) : LuaResult.None;
    }

    /// <summary>
    /// <c>logic.pl_sacrificeStarted(p, sacrifice)</c> S 005b0340: the player's running sacrifices hold the definition.
    /// </summary>
    [LuaFunction("pl_sacrificeStarted", Class = BindingClass.Query)]
    public LuaResult SacrificeStarted(LuaArgs a) =>
        ActivePlayer(a) is { } p ? LuaResult.Of(Sys<SacrificeSystem>()?.SacrificeStarted(p.Index, a.Int(1)) ?? false) : LuaResult.None;

    /// <summary>
    /// <c>logic.pl_sacrificeStartedOnContinent(p, sacrifice, x, y)</c> S 005b0430: the player's running sacrifices in order; one
    /// of the definition whose building's anchor cell is on the continent of the cell (<c>NMap::Continents::GetContinentAt</c>)
    /// pushes <c>true</c>; otherwise <b>nothing</b>, never <c>false</c>.
    /// </summary>
    [LuaFunction("pl_sacrificeStartedOnContinent", Class = BindingClass.Query)]
    public LuaResult SacrificeStartedOnContinent(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p || !ValidCell(a.Int(2), a.Int(3))) return LuaResult.None;
        if (Sys<MapSystem>() is not { } map || Sys<SacrificeSystem>() is not { } sacrifices) return LuaResult.None;
        int continent = map.ContinentAt(Cell(a, 2));
        int id = a.Int(1);
        var village = Sys<VillageSystem>();
        foreach (var s in sacrifices.PlayerData(p.Index).Sacrifices)
            if (s.DefinitionId == id && village?.ById(s.Building) is { } b && map.InMap(b.Cell) && map.ContinentAt(b.Cell) == continent)
                return LuaResult.Of(true);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.pl_sendOrderSacrificeMessage(p, sacrifice)</c> S 005b1000 (only <c>p &lt; 8</c> tested): <c>!Player orders
    /// sacrifice</c> with the player's name, then <c>!Sacrifice ordered</c> with the definition's name, each a type-4 message
    /// without a position to every active player but <c>p</c> (<c>PlayerMessages_SendToAllExcept</c> S 005c0120). An unknown
    /// definition is a null dereference in the original; [deviation: crash] S 005b1000: a Lua error here, after the first
    /// message.
    /// </summary>
    [LuaFunction("pl_sendOrderSacrificeMessage", Class = BindingClass.Msg)]
    public LuaResult SendOrderSacrificeMessage(LuaArgs a)
    {
        int p = a.Int(0);
        if (!IsSlot(p) || Sys<PlayerTable>() is not { } table) return LuaResult.None;
        SendToAllExcept(table, p, "!Player orders sacrifice", table[p].Name);
        var def = Sys<SacrificeSystem>()?.Definition(a.Int(1))?.Definition as SacrificeDef
                  ?? throw new LuaBindingException($"no sacrifice definition {(uint)a.Int(1):x8}");
        SendToAllExcept(table, p, "!Sacrifice ordered", def.Name);
        return LuaResult.None;
    }

    static void SendToAllExcept(PlayerTable table, int except, string key, string arg)
    {
        for (int i = 0; i < PlayerTable.SlotCount; i++)
            if (i != except && table[i].Active)
                World.Emit(new MessagePosted(i, key, SacrificeMessageType, MapPos.None) { Args = new[] { arg } });
    }

    /// <summary>
    /// The message type of the sacrifice messages (<c>PlayerMessages_SendToAllExcept(4, ...)</c>).
    /// </summary>
    public static int SacrificeMessageType => 4;

    // ---- changes

    /// <summary>
    /// <c>logic.pl_changeTeam(p, team)</c> → <c>NLogic::System::SetPlayerTeam</c> S 00527b30 (players-victory.md §3.12): the team
    /// written; for every building of the player in the village's territory-building list (+0x3c) whose territory updater is
    /// active, <c>ExploreArea(anchor, explore radius (+0xac), player)</c>, so the new allies share the view; then
    /// <c>spotted[j] = 1</c> for every active slot <c>j</c> that is not an enemy. The reverse direction is not set.
    /// </summary>
    [LuaFunction("pl_changeTeam", Class = BindingClass.Sim)]
    public LuaResult ChangeTeam(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p) return LuaResult.None;
        p.SetTeam(a.Int(1));
        if (Sys<VillageSystem>() is { } village && Sys<MapSystem>() is { } map)
            foreach (var b in village.TerritoryBuildings.ToArray())
                if (b.Owner == p.Index && b.TerritoryActive) map.ExploreArea(b.Cell, b.Definition.Military.ExploreRadius, p.Index);
        var table = Sys<PlayerTable>()!;
        for (int j = 0; j < PlayerTable.SlotCount; j++)
            if (table[j].Active && !p.IsEnemyOf(table[j])) p.SetSpotted(j);
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.pl_changePlayer(from, to)</c> S 005ad4e0 → <c>NLogic::System::TransferPlayerAssets</c> S 00529040, inside one
    /// map-update batch: the cells of <c>from</c>'s flags without a building or whose building is under construction, and the
    /// paths of its streets that are not water streets (type 2), are remembered; the buildings transferred
    /// (<see cref="VillageSystem.TransferAllBuildingsOfPlayer"/>); <c>from</c>'s settlers removed (<c>RemoveSettlersOfPlayer</c>
    /// S 00654bd0: the six kind vectors in order, each in vector order); <c>from</c>'s flags removed, last to first; the remembered
    /// flags placed for <c>to</c> (<c>Logic_PlaceFlag</c>) and the remembered streets built for <c>to</c> as land streets, each with a
    /// carrier on it (<c>NNet::Street::SpawnCarrier</c> S 00668be0); the ships transferred
    /// (<see cref="NavySystem.TransferShipsOfPlayer"/>). [deviation: crash] S 00668be0: the original's <c>SpawnCarrier</c> on a
    /// street that could not be built would dereference null; here that street is skipped.
    /// </summary>
    [LuaFunction("pl_changePlayer", Class = BindingClass.Sim)]
    public LuaResult ChangePlayer(LuaArgs a)
    {
        if (ActivePlayer(a, 0) is not { } from || ActivePlayer(a, 1) is not { } to) return LuaResult.None;
        var village = Sys<VillageSystem>();
        var net = Sys<StreetNetSystem>();
        var settlers = Sys<SettlerSystem>();
        World.MapBatch.Begin();
        var flagCells = new List<MapPos>();
        var streetPaths = new List<List<MapPos>>();
        if (net is not null)
        {
            foreach (var f in net.FlagsOf(from.Index))
                if (!f.Building.IsValid || village?.ById(f.Building) is not { } fb || fb.UnderConstruction) flagCells.Add(f.Cell);
            foreach (var s in net.Streets(from.Index))
                if (s.StreetType != StreetType.Water) streetPaths.Add(s.Path.ToList());
        }
        village?.TransferAllBuildingsOfPlayer(from.Index, to.Index);
        if (settlers is not null)
            for (var kind = SettlerType.Worker; kind <= SettlerType.Npc; kind++)
                foreach (var s in settlers.Of(kind).Where(s => s.Owner == from.Index).ToArray())
                    settlers.RemoveSettler(s);
        if (net is not null)
        {
            while (net.FlagsOf(from.Index) is { Count: > 0 } flags)
                if (net.RemoveFlag(flags[^1].Id) < 0) break;
            foreach (var cell in flagCells) net.LogicPlaceFlag(to.Index, cell);
            foreach (var path in streetPaths)
                if (net.BuildStreet(to.Index, path, StreetType.Land) is { } street) SpawnStreetCarrier(net, street);
        }
        Sys<NavySystem>()?.TransferShipsOfPlayer(from.Index, to.Index);
        World.MapBatch.End();
        return LuaResult.None;
    }

    /// <summary>
    /// <c>NNet::Street::SpawnCarrier</c> S 00668be0: a carrier of the street-carrier good (<c>good_helper</c>,
    /// <see cref="GoodRulesDef.StreetCarrier"/>) created for the street's owner on its middle cell
    /// (<c>NSettlers::System::CreateCarrier</c>), linked to the first slot (<c>StreetLink_LinkCarrierSlot78</c>) and set waiting
    /// for a package (<c>Carrier::StartWaitForPackage</c>), with no walk.
    /// </summary>
    static void SpawnStreetCarrier(StreetNetSystem net, Street street)
    {
        if (World.Registry is not { } registry || Sys<SettlerSystem>() is not { } settlers || Sys<TransportSystem>() is not { } transport) return;
        var good = registry.Entries(BaseKinds.Good).FirstOrDefault(e => GoodRulesDef.Of(e)?.StreetCarrier == true);
        if (good is null || settlers.CreateSettler(street.Owner, street.Mid, good, false) is not Carrier carrier) return;
        net.LinkCarrier(street, carrier.Id, 1);
        carrier.SetStateAndStartMovie(transport.MoviesOf(carrier).WaitForPackage, SettlerStates.CarrierWaitForPackage);
    }

    /// <summary>
    /// <c>logic.pl_setName(p, name)</c>: <c>Player::SetName</c>; the name is shown as it is, not as a text key.
    /// </summary>
    [LuaFunction("pl_setName", Class = BindingClass.Sim)]
    public LuaResult SetName(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p) return LuaResult.None;
        string name = a.String(1);
        p.Rename(name, false);
        World.Emit(new PlayerRenamed(p.Index, name, false));
        return LuaResult.None;
    }

    // ---- stocks of the first finished depot (village list +0x20)

    /// <summary>
    /// <c>logic.pl_clearResource(p, good)</c> S 005acc10: the whole count of the good removed (<c>Stock::RemoveEntry</c>) from the
    /// store stock of the player's first finished depot (<see cref="FirstFinishedDepot"/>); nothing without one.
    /// </summary>
    [LuaFunction("pl_clearResource", Class = BindingClass.Sim)]
    public LuaResult ClearResource(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p || FirstFinishedDepot(p.Index) is not { } depot) return LuaResult.None;
        if (Good(a.Int(1)) is { } good) depot.OutputStock.RemoveEntry(good, depot.OutputStock.GetCount(good));
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.pl_halfResources(p)</c> S 005b0d90: every count of that depot's store stock written as <c>count / 2</c> in the tree
    /// (an entry stays at 0; the unit total is not changed, <see cref="Stock.HalveEntries"/>).
    /// </summary>
    [LuaFunction("pl_halfResources", Class = BindingClass.Sim)]
    public LuaResult HalfResources(LuaArgs a)
    {
        if (ActivePlayer(a) is { } p && FirstFinishedDepot(p.Index) is { } depot) depot.OutputStock.HalveEntries();
        return LuaResult.None;
    }

    /// <summary>
    /// <c>logic.pl_removeResource(p, good, amount)</c> S 005b05d0: the depot list (+0x20) in order, finished buildings of the player
    /// only: <c>min(remaining, count)</c> removed from each store stock until the remaining amount is below 1 or the list ends.
    /// </summary>
    [LuaFunction("pl_removeResource", Class = BindingClass.Sim)]
    public LuaResult RemoveResource(LuaArgs a)
    {
        if (ActivePlayer(a) is not { } p || Sys<VillageSystem>() is not { } village) return LuaResult.None;
        var good = Good(a.Int(1));
        int remaining = a.Int(2);
        foreach (var b in village.DepotBuildings.ToArray())
        {
            if (remaining < 1) break;
            if (!b.Finished || b.Owner != p.Index) continue;
            int n = good is null ? 0 : b.OutputStock.GetCount(good);
            if (remaining < n) n = remaining;
            if (good is not null) b.OutputStock.RemoveEntry(good, n);
            remaining -= n;
        }
        return LuaResult.None;
    }
}
