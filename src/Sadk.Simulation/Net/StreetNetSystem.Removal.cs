using System.Runtime.CompilerServices;
using Core.Game.Logic;
using Core.Game.Map;
using Core.Game.Net.Kernels;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine;

namespace Core.Game.Net;

/// <summary>
/// Removing flags, streets on lost territory, and the per-tick update of step 7 (streets-transport.md §3.3, §3.7, §4).
/// </summary>
public sealed partial class StreetNetSystem
{
    RegistryEntry? streetCarrierGood;
    bool streetCarrierLooked;
    PlayerTable? players;

    /// <summary>
    /// <c>NNet::System::RemoveFlag(id)</c> S 00665c10: in a map-update batch, every street of the flag removed (the first link
    /// again and again), the flag stable-erased from its owner's list, destroyed (<see cref="DestroyFlag"/>) and erased from
    /// the id map, the construction map invalidated around its cell, and a building it belonged to removed
    /// (<see cref="IStreetNetHooks.RemoveBuilding"/>). Returns the index in the owner's list where the next flag now is, or
    /// −1 when no player has the flag.
    /// </summary>
    [ModApi]
    public int RemoveFlag(EntityId id)
    {
        for (int p = 0; p < flagById.Length; p++)
        {
            if (!flagById[p].TryGetValue(id, out var flag)) continue;
            World.MapBatch.Begin();
            while (flag.Links.Count > 0)
                if (!RemoveStreet(flag.Links[0].Street.Id)) break;
            var building = flag.Building;
            var cell = flag.Cell;
            int index = flagsByPlayer[p].IndexOf(flag);
            flagsByPlayer[p].RemoveAt(index);
            DestroyFlag(flag);
            flagById[p].Remove(id);
            flags.Remove(id);
            World.MapBatch.InvalidateConstructionAround(cell, Map.Width, Map.Height);
            if (building.IsValid)
                foreach (var h in hooks) h.RemoveBuilding(building);
            World.MapBatch.End();
            return index;
        }
        return -1;
    }

    /// <summary>
    /// <c>NNet::Flag::dtor</c> S 0066a8d0, in order: "removed" raised (<c>NetObjectRemoving</c>), object layer 0 of the cell
    /// cleared, the building unlinked, any street link left unlinked, then the packages, orders, queued settlers and the
    /// harbour (<see cref="IStreetNetHooks.FlagDestroyed"/>).
    /// [decision: closed — the last step of RemoveFlag, which a mod calls]
    /// </summary>
    void DestroyFlag(Flag flag)
    {
        World.Emit(flag.Removed(RemoveReason.Removed));
        if (Map.ObjectAt(flag.Cell, EntityKind.Flag) == flag.Id) Map.ClearObject(flag.Cell, EntityKind.Flag);
        flag.Building = EntityId.None;
        while (flag.Links.Count > 0)
        {
            var street = flag.Links[0].Street;
            if (street.Start is { } a && street.End is { } b) UnlinkFlags(a, b, street);
            else flag.RemoveLink(street, flag.Links[0].Other);
        }
        foreach (var h in hooks) h.FlagDestroyed(flag);
    }

    /// <summary>
    /// <c>Flag::GetRemoveBlockReason</c> S 00669f70, the gate of command 0x20005: with a building, its reason (3 in a fight,
    /// 2 the headquarters type, 4 not player-buildable); then 1 for a harbour flag whose cell is still its owner's territory;
    /// else 0.
    /// </summary>
    public int RemoveBlockReason(Flag flag)
    {
        if (flag.Building.IsValid)
            foreach (var h in hooks)
                if (h.BuildingRemoveBlockReason(flag.Building) is var r and not 0) return r;
        if (flag.Harbour.IsValid && Map.Query.IsPlayerTerritoryCell(flag.Cell, flag.Owner, false, false)) return 1;
        return 0;
    }

    /// <summary>
    /// The streets' part of <c>NNet::System::RemoveForeignStreetsInRadius(pos, radius)</c> S 00665930 (its caller is
    /// <c>MapModifier::OnTerritoryChangedAt</c>): every cell of the spiral; a street in object layer 2 there goes when the cell
    /// is a border cell or its owner is not the street's (<c>S 00665690</c>).
    /// [decision: closed — a step of the territory refresh under the source operations]
    /// </summary>
    void OnRemoveForeignStreets(MapPos cell, int radius)
    {
        foreach (var c in HexGrid.SpiralWalk(cell, radius))
        {
            if (!Map.InMap(c)) continue;
            if (FindStreet(Map.ObjectAt(c, EntityKind.Street)) is not { } street) continue;
            if (Map.HasBits(c, GridBits.Border) || Map.TerritoryAt(c) != street.Owner) RemoveStreet(street.Id);
        }
    }

    /// <summary>
    /// <c>NNet::System::RemoveStreetsOutsideTerritory</c> S 00665750 (its caller is <c>MapModifier::RefreshTerritoryAll</c>):
    /// every street except sea streets with a path cell not owned by its player goes, players 0..7, streets in list order.
    /// </summary>
    public void RemoveStreetsOutsideTerritory()
    {
        for (int p = 0; p < streetsByPlayer.Length; p++)
        {
            var streets = streetsByPlayer[p];
            for (int i = 0; i < streets.Count;)
            {
                var s = streets[i];
                if (!s.StreetKind.IsRoute && s.Path.Any(c => Map.TerritoryAt(c) != s.Owner))
                {
                    RemoveStreet(s.Id);
                    continue;
                }
                i++;
            }
        }
    }

    /// <summary>
    /// <c>NNet::System::Update</c> S 00665ef0, step 7: (a) in a map-update batch, players 0..7, flags in list order: a flag
    /// whose cell is no longer its owner's land (<c>Flag::IsOutsideOwnTerritory</c> S 00669e30:
    /// <see cref="GameQuery.IsPlayerTerritoryCell"/> without water or border) is removed and the scan goes on with the
    /// flag that moved into its place; (b) outside the batch, players 0..7, streets in list order: <see cref="UpdateStreet"/>
    /// for every attached street.
    /// </summary>
    public override void Update()
    {
        World.MapBatch.Begin();
        for (int p = 0; p < flagsByPlayer.Length; p++)
        {
            var flags = flagsByPlayer[p];
            for (int i = 0; i < flags.Count;)
            {
                var f = flags[i];
                if (!Map.Query.IsPlayerTerritoryCell(f.Cell, f.Owner, false, false))
                {
                    int next = RemoveFlag(f.Id);
                    i = next < 0 ? i + 1 : next;
                }
                else i++;
            }
        }
        World.MapBatch.End();
        for (int p = 0; p < streetsByPlayer.Length; p++)
        {
            var streets = streetsByPlayer[p];
            for (int i = 0; i < streets.Count; i++)
                if (streets[i].Attached) UpdateStreet(streets[i]);
        }
    }

    IStreetUpgradeRule? streetUpgrade;
    IStreetSplitRule? streetSplit;

    /// <summary>
    /// The match's <c>net.streetSplit</c> (<see cref="IStreetSplitRule"/>).
    /// </summary>
    [ModApi]
    public IStreetSplitRule StreetSplit => streetSplit ??= World.Rules.TryGet<IStreetSplitRule>(out var r) ? r : new CoreGameStreetSplit();

    /// <summary>
    /// The match's <c>net.streetUpgrade</c> (<see cref="IStreetUpgradeRule"/>).
    /// </summary>
    [ModApi]
    public IStreetUpgradeRule StreetUpgrade => streetUpgrade ?? ResolveStreetUpgrade();

    // core.game's rule is the match's alone (its exact class): the streets' update runs its answers without the query
    bool streetUpgradeAlone;

    [MethodImpl(MethodImplOptions.NoInlining)]
    IStreetUpgradeRule ResolveStreetUpgrade()
    {
        var rule = World.Rules.TryGet<IStreetUpgradeRule>(out var r) ? r : new CoreGameStreetUpgrade();
        streetUpgradeAlone = rule.GetType() == typeof(CoreGameStreetUpgrade);
        return streetUpgrade = rule;
    }

    /// <summary>
    /// <c>NNet::Street::Update</c> S 00668e10 (<see cref="StreetTraffic"/>): the measuring period, the upgrade of a busy land
    /// street when the owner's tribe has a second carrier (<c>tp_setSecondCarrierId</c>; "street upgraded" raised), then an
    /// order for the empty slot when the street has no open order: the street-carrier settler good
    /// (<see cref="GoodRulesDef.StreetCarrier"/>) for a land or water street, the tribe's second carrier for an upgraded
    /// one (<see cref="IStreetNetHooks.CreateStreetOrder"/>, the village's order system). The upgrade and the order are the
    /// match's <c>net.streetUpgrade</c> (<see cref="StreetUpgrade"/>); with core.game's rule alone its answers run directly,
    /// without the query.
    /// [decision: closed — a step of the territory refresh under the source operations]
    /// </summary>
    void UpdateStreet(Street street)
    {
        var tribe = (players ??= World.System<PlayerTable>())[street.Owner].TribeDef;
        var second = tribe?.SecondCarrier?.Entry;
        var rule = StreetUpgrade;
        bool upgraded;
        var order = streetUpgradeAlone
            ? street.Traffic.UpdateAlone(street.Length, street.StreetKind, second, street.Carrier.IsValid, street.SecondCarrier.IsValid,
                street.Orders.Count > 0, out upgraded)
            : street.Traffic.Update(street.Length, rule, new StreetUpgradeQuery(street.Owner, tribe, street.Traffic.Type,
                street.Traffic.AvgTraffic, second, street.Carrier.IsValid, street.SecondCarrier.IsValid, street.Orders.Count > 0)
            {
                Kind = street.StreetKind,
            }, out upgraded);
        if (upgraded) World.Emit(new StreetUpgraded(street.Id, street.Owner));
        var good = order switch
        {
            StreetOrder.FirstCarrier => StreetCarrierGood(),
            StreetOrder.SecondCarrier => second,
            _ => null,
        };
        if (good is null) return;
        foreach (var h in hooks)
            if (h.CreateStreetOrder(street, good) is { } id)
            {
                street.Orders.Add(id);
                break;
            }
    }

    // the good whose rules name it the street carrier (good_helper in the original, GoodRulesDef.StreetCarrier attached by
    // core.game's data stage, Logic/GoodRules.cs), the first in registry order; none when no good carries the rule
    RegistryEntry? StreetCarrierGood()
    {
        if (streetCarrierLooked) return streetCarrierGood;
        streetCarrierLooked = true;
        if (World.Registry is { } r)
            streetCarrierGood = r.Entries(Sadk.Engine.Content.BaseKinds.Good).FirstOrDefault(e => GoodRulesDef.Of(e)?.StreetCarrier == true);
        return streetCarrierGood;
    }
}
