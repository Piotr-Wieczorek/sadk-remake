using Core.Game.Map;
using Core.Game.Navy;
using Sadk.Engine.Simulation;

namespace Core.Game.Net;

// The flags of the street net (NNet::System, streets-transport.md §2.1, §3.1): per player the flags in creation order and by
// id, the net-continent index, and the placement of a flag. The streets, the planner and transport are further parts of
// this partial class; where they join the flag code there is a partial method for them (a street split at a new flag, the
// foreign streets removed after a territory change, their own entities and checksum fields).
public sealed partial class StreetNetSystem : IEntityProvider
{
    readonly List<Flag>[] flagsByPlayer = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new List<Flag>()).ToArray();
    readonly SortedDictionary<EntityId, Flag>[] flagById = Enumerable.Range(0, PlayerTable.SlotCount).Select(_ => new SortedDictionary<EntityId, Flag>()).ToArray();
    readonly SortedDictionary<EntityId, Flag> flags = new();

    /// <summary>
    /// +0x88: a player's flags in creation order.
    /// </summary>
    public IReadOnlyList<Flag> FlagsOf(int player) => flagsByPlayer[player];

    /// <summary>
    /// Every flag by ascending id.
    /// </summary>
    public IReadOnlyCollection<Flag> Flags => flags.Values;

    /// <summary>
    /// +0x290: the index between net continents and map continents.
    /// </summary>
    public NetContinentIndex NetContinents { get; } = new();

    public Flag? FlagById(EntityId id) => flags.GetValueOrDefault(id);

    /// <summary>
    /// <c>NNet::System::FindFlagAt(player, cell)</c> (S 00664d70 and its sibling): the player's flag whose id object layer 0 of
    /// the cell holds, or null.
    /// </summary>
    public Flag? FindFlagAt(int player, MapPos cell)
    {
        var map = World.System<MapSystem>();
        if (!map.InMap(cell) || !PlayerTable.IsSlot(player)) return null;
        var id = map.ObjectAt(cell, CellLayer.Flag);
        return id.IsValid ? flagById[player].GetValueOrDefault(id) : null;
    }

    /// <summary>
    /// <c>Logic_PlaceFlag(player, cell)</c> S 00538cd0 (read 2026-10-16), the common entry of the flag command, the computer
    /// players and the entrance flags: <see cref="PlaceFlag"/>, then, when a harbour stands on the cell, the harbour linked to
    /// the flag (<c>NavyLink_LinkHarborBuilding</c>, <see cref="NavySystem.AttachFlag"/>). No placement test: callers make it.
    /// </summary>
    public Flag LogicPlaceFlag(int player, MapPos cell)
    {
        var flag = PlaceFlag(player, cell);
        if (World.TryGetSystem<NavySystem>(out var navy))
            foreach (var h in navy.Harbours)
                if (h.Cell == cell)
                {
                    navy.AttachFlag(h, flag);
                    break;
                }
        return flag;
    }

    /// <summary>
    /// <c>NNet::System::PlaceFlag(player, cell)</c> S 00666900 (read 2026-10-16): when a street passes the cell, the street net
    /// splits it (or takes an unattached one off the map and back) and makes the flag itself (<see cref="PlaceFlagOnStreet"/>);
    /// otherwise a new flag (<see cref="CreateFlag"/>) is registered. Then the doodads the flag obstructs are checked and the
    /// construction flags around the cell invalidated.
    /// </summary>
    public Flag PlaceFlag(int player, MapPos cell)
    {
        Flag? flag = null;
        PlaceFlagOnStreet(player, cell, ref flag);
        if (flag is null)
        {
            flag = CreateFlag(cell, player);
            RegisterFlag(flag);
        }
        var batch = World.MapBatch;
        batch.MarkDoodads(new GridRect(cell.X, cell.Y, cell.X, cell.Y));
        var map = World.System<MapSystem>();
        batch.InvalidateConstructionAround(cell, map.Width, map.Height);
        return flag;
    }

    /// <summary>
    /// The street split of <see cref="PlaceFlag"/> (S 00666900 steps 2 and 3): when object layer 2 of the cell names a street,
    /// the street net splits an attached street at the cell (its carrier taken over) or takes an unattached one off the map,
    /// makes and registers the flag through <see cref="CreateFlag"/> and <see cref="RegisterFlag"/> at the original's point,
    /// and builds the halves (or registers the street again). Without a street it leaves <c>flag</c> null.
    /// </summary>
    partial void PlaceFlagOnStreet(int player, MapPos cell, ref Flag? flag);

    /// <summary>
    /// <c>NNet::Flag::ctor(cell, owner)</c> S 0066b010 (read 2026-10-16): three new ids in this order, the flag's and its two net
    /// continents' (kind 0, kind 1; not entered into <see cref="NetContinents"/>); the net's parts of the flag (the package
    /// stacks); the terrain flattened around the cell (<see cref="MapSystem.FlattenAroundCell"/>); the "net object added"
    /// event; the flag's id into object layer 0 of the cell.
    /// </summary>
    public Flag CreateFlag(MapPos cell, int player)
    {
        var map = World.System<MapSystem>();
        var flag = new Flag { Owner = player, Cell = cell, FinePos = cell.SampleVertex };
        flag.Id = World.Ids.NewId();
        flag.SetNetContinent(0, World.Ids.NewId());
        flag.SetNetContinent(1, World.Ids.NewId());
        flag.Created(this);
        map.FlattenAroundCell(cell);
        World.Emit(flag.Added(AddReason.Placed));
        map.SetObject(cell, CellLayer.Flag, flag.Id);
        return flag;
    }

    /// <summary>
    /// <c>NNet::System::RegisterFlag</c>: appended to the owner's flags and entered into the owner's id map.
    /// </summary>
    public void RegisterFlag(Flag flag)
    {
        flagsByPlayer[flag.Owner].Add(flag);
        flagById[flag.Owner][flag.Id] = flag;
        flags[flag.Id] = flag;
    }

    /// <summary>
    /// <c>NNet::System::RemoveForeignStreetsInRadius(cell, radius)</c>, step 4 of a territory change
    /// (<see cref="MapSystem.OnTerritoryChangedAt"/>).
    /// </summary>
    internal void RemoveForeignStreetsInRadius(MapPos cell, int radius) => OnRemoveForeignStreets(cell, radius);

    /// <summary>
    /// The streets' part of <see cref="RemoveForeignStreetsInRadius"/>: streets within <c>radius</c> of the cell that cross
    /// territory not their owner's are removed.
    /// </summary>
    partial void OnRemoveForeignStreets(MapPos cell, int radius);

    public bool TryGetEntity(EntityId id, out object entity)
    {
        if (flags.TryGetValue(id, out var f))
        {
            entity = f;
            return true;
        }
        object? other = null;
        FindOtherEntity(id, ref other);
        entity = other!;
        return other is not null;
    }

    public void Query(EntityKind kind, GridRect cells, ICollection<EntityId> into)
    {
        if (kind == EntityKind.Flag)
            foreach (var f in flags.Values)
                if (cells.Contains(f.Cell)) into.Add(f.Id);
        QueryOther(kind, cells, into);
    }

    /// <summary>
    /// The street net's other entities (streets) for <see cref="TryGetEntity"/>.
    /// </summary>
    partial void FindOtherEntity(EntityId id, ref object? entity);

    /// <summary>
    /// The street net's other entities for <see cref="Query"/>.
    /// </summary>
    partial void QueryOther(EntityKind kind, GridRect cells, ICollection<EntityId> into);

    /// <summary>
    /// The flags in the remake's canonical form (per player in creation order: id, cell, the two net continents, the building),
    /// then the street net's other parts (<see cref="WriteOtherChecksum"/>). The original's net checksum order is not settled.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        // [TODO] S 00664550: NNet::System::StoreForChecksum writes the initialised byte, the flag count, per flag the owner and
        //        Flag::Store, the street count, per street the owner and Street::Store, the 16 path-cost caches and
        //        NetContinentIds::Store; this layout is the remake's own (crossplay checksums cannot match yet)
        foreach (var list in flagsByPlayer)
        {
            w.Int32(list.Count);
            foreach (var f in list)
            {
                w.Int64(f.Id.Value);
                w.Int32(f.Cell.X);
                w.Int32(f.Cell.Y);
                w.Int64(f.NetContinent(0).Value);
                w.Int64(f.NetContinent(1).Value);
                w.Int64(f.Building.Value);
            }
        }
        WriteOtherChecksum(w);
    }

    public override void WriteState(ChecksumWriter w)
    {
        WriteChecksum(w);
        foreach (var f in flags.Values)
        {
            w.Int32(f.SearchMark);
            w.Int32(f.LastServedTicket);
            w.Int64(f.Harbour.Value);
        }
        NetContinents.WriteState(w);
    }

    /// <summary>
    /// The street net's other checksum fields.
    /// </summary>
    partial void WriteOtherChecksum(ChecksumWriter w);
}
