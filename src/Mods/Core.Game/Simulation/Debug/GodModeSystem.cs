using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The remake's god mode, a debug feature the original does not have (sadk-resurrected docs/sim/camera-input-cutscenes.md §3.12,
/// village-buildings.md §3.2): a god player's buildings are placed complete, its depots never run short of any good of its tribe,
/// soldiers of every level included, and it sees the whole map. Each part is one of the original's own paths, applied to the god
/// players only and kept on:
/// <list type="bullet">
/// <item><description>placement: the batch-editing branch of <c>Building::ctor_Place</c> S 0055d980 and
/// <c>Construction::StartWithType</c> S 0055efa0, which the original takes only while its editor populates a map (the query of
/// <c>NLogic::System+0x38</c>, vtable +4, asked for the whole game). The village asks it per owner
/// (<see cref="IVillageBatchEditing"/>): the construction completes at once, the territory is activated, then the worker is
/// spawned inside, a headquarters gets its initial stock, any other territory building one soldier of kind 0. An upgrade starts
/// through <c>StartWithType</c> too, so it completes in the building's next update. The rest of batch editing (no village and
/// settler ticks, streets with their carriers at once, removals without spill) stays off: those are global in the original and
/// would change the other players' game;</description></item>
/// <item><description>stocks: <c>ItsLikeAJackpot</c> (<c>nMenu::Game::Cheat_FillStoreWithGoods</c> S 005eba50), made
/// continuous. The cheat adds 10 of every good of the tribe's two lists (<c>tp_addGood</c>, then <c>tp_addJob</c>: the wares,
/// the second carrier and the soldier ranks of both kinds) whose good type is neither 2 nor 3 (the groups) to the output stock of
/// the player's first completed depot (<c>FindCompletedBuildingOfPlayerInList20</c> S 00558730). Here every completed depot of a
/// god player is topped up to <see cref="StockLevel"/> of each such good, every tick before the village, a settler good only
/// where the building takes it (<see cref="VillageSystem.CanAcceptSettler(Building, RegistryEntry)"/>: soldiers in the headquarters, not in a store).
/// Nothing else changes: the transport carries the goods from the depots to the sites and workshops as for any player, and the
/// headquarters serves the soldier orders with its highest level first, so garrisons fill from it;</description></item>
/// <item><description>sight: <c>WhatCanEyeSee</c> (<c>nMenu::Game::OnKeyDown</c> S 005ec340:
/// <c>MapModifier::ExploreArea(map centre, map height, player)</c>), at the start and whenever the mode is switched on.</description></item>
/// </list>
/// The god players start as the setup names them (<see cref="MatchSetup.GodPlayers"/>) and change through the debug command
/// <see cref="DebugGodMode"/>; the flags are saved in the remake's extension part and hashed while any player is a god, so a
/// session without gods keeps the checksums it had. A network match has no gods (<see cref="MatchSetup.Network"/>): the original's
/// peers would not follow.
/// </summary>
[SimSystem("core.game.godmode", After = "core.game.players", Before = "core.game.mapbatch.begin")]
public sealed partial class GodModeSystem : SimSystem, IVillageBatchEditing
{
    readonly bool[] gods = new bool[PlayerTable.SlotCount];

    /// <summary>
    /// The count a god player's depots hold of each good after the top-up: the remake's own value (the original's cheat adds 10
    /// each time it is typed). Production and orders take a few units per tick at most, so a depot never runs dry.
    /// </summary>
    public static int StockLevel => 100;

    /// <summary>
    /// Whether the player is a god now.
    /// </summary>
    public bool IsGod(int player) => PlayerTable.IsSlot(player) && gods[player];

    /// <summary>
    /// The god players now, ascending.
    /// </summary>
    public IReadOnlyList<int> Gods => Enumerable.Range(0, gods.Length).Where(i => gods[i]).ToArray();

    /// <summary>
    /// A god's buildings are placed in batch editing, except a ship-building site (size flag <c>SizeShip</c> 0x10, the flag the
    /// village's and the constructor's own rules test, <see cref="VillageSystem.ShipSiteSize"/>): its construction is the ship's,
    /// which only a constructor arriving at the site creates (<c>Constructor::UpdateShipConstruction</c> S 0065e770, navy.md
    /// §3.3). Batch editing would complete the site at once, so no constructor would come and the site would stand finished
    /// without a ship: [known] <c>Building::ctor_Place</c> S 0055d980 / <c>Construction::StartWithType</c> S 0055efa0 call
    /// <c>Construction::Complete</c> S 0055ef00 with no ship case, which with no ship yet (shipRef invalid) sets both remaining
    /// values to 0; <c>Construction::Update</c> S 0055ea90 then never orders a builder (<c>RequestBuilder</c> S 0055e970), and the
    /// ship is created only by S 0065e770 through <c>FindShipPlacement</c> S 005b4370. Built normally, its materials come from
    /// the god's full depots and the ship rises on the slipway (the remake's own exception, accepted by the maintainer).
    /// </summary>
    bool IVillageBatchEditing.IsBatchEditing(int owner, BuildingDef type) => IsGod(owner) && type.Size != VillageSystem.ShipSiteSize;

    /// <summary>
    /// The setup's gods, none in a network match.
    /// </summary>
    public override void Start(MatchSetup setup)
    {
        Array.Clear(gods);
        if (setup.Network) return;
        foreach (var p in setup.GodPlayers)
            if (PlayerTable.IsSlot(p)) gods[p] = true;
    }

    /// <summary>
    /// A new game: each god sees the whole map, after the players and their start buildings exist; a network setup with gods is
    /// reported.
    /// </summary>
    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase != WorldBuildPhase.NewGame) return;
        if (build.Setup.Network && build.Setup.GodPlayers.Count > 0)
            build.Warn($"the setup names god players ({string.Join(", ", build.Setup.GodPlayers)}) in a network match: ignored");
        foreach (var p in Gods) Reveal(p);
    }

    /// <summary>
    /// Switches the mode for a player (<see cref="DebugGodMode"/>); switched on, the player sees the whole map.
    /// </summary>
    public void Set(int player, bool on)
    {
        if (!PlayerTable.IsSlot(player) || gods[player] == on) return;
        gods[player] = on;
        if (on) Reveal(player);
    }

    /// <summary>
    /// <c>WhatCanEyeSee</c> (S 005ec340): <c>ExploreArea((width / 2, height / 2), height, player)</c>.
    /// </summary>
    void Reveal(int player)
    {
        if (!World.TryGetSystem<MapSystem>(out var map) || map.Width == 0 || !World.System<PlayerTable>().IsActive(player)) return;
        map.ExploreArea(new MapPos(map.Width / 2, map.Height / 2), map.Height, player);
    }

    /// <summary>
    /// Every completed depot of a god player, in the village's depot order, topped up (<see cref="TopUp"/>).
    /// </summary>
    public override void Update()
    {
        if (Array.IndexOf(gods, true) < 0 || !World.TryGetSystem<VillageSystem>(out var village)) return;
        var table = World.System<PlayerTable>();
        foreach (var b in village.DepotBuildings)
            if (IsGod(b.Owner) && b.Finished && table[b.Owner].TribeDef is { } tribe) TopUp(village, b, tribe);
    }

    /// <summary>
    /// The goods of <c>Cheat_FillStoreWithGoods</c> S 005eba50 (the tribe's goods, then its jobs; good types 2 and 3 skipped)
    /// brought up to <see cref="StockLevel"/> in the building's output stock; a settler good only where the building takes it.
    /// </summary>
    void TopUp(VillageSystem village, Building b, TribeDef tribe)
    {
        bool changed = false;
        foreach (var list in new[] { tribe.Goods, tribe.Jobs })
            foreach (var r in list)
            {
                if (r.Entry is not { Definition: GoodDef { Type: not (GoodType.WareGroup or GoodType.EitherGroup) } good } entry) continue;
                if (good.Type == GoodType.Settler && !village.CanAcceptSettler(b, entry)) continue;
                int missing = StockLevel - b.OutputStock.GetCount(entry);
                if (missing <= 0) continue;
                b.OutputStock.AddEntry(entry, missing);
                changed = true;
            }
        if (changed) World.Emit(new BuildingStockChanged(b.Id));
    }

    /// <summary>
    /// The god flags, while any player is a god (a session without gods hashes as before the mode existed).
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        if (Array.IndexOf(gods, true) < 0) return;
        foreach (var g in gods) w.Bool(g);
    }
}

/// <summary>
/// A debug command of the remake, not the original's (it has no original id and maps to no original event): switches the god
/// mode (<see cref="GodModeSystem"/>) of a player on or off; <c>Player</c> −1 is the sender. Refused in a network match
/// (<see cref="MatchSetup.Network"/>), as every debug command is, and for a player that is not active.
/// </summary>
[GameCommand("core.game.debug.godmode")]
public sealed record DebugGodMode(int Player = -1, bool On = true) : IGameCommand
{
    public CommandResult Validate(CommandContext ctx)
    {
        var world = ctx.World;
        if (world.Setup.Network) return CommandResult.Refused("debug-offline-only");
        if (!world.TryGetSystem<GodModeSystem>(out _)) return CommandResult.Refused("no-god-mode");
        if (!world.System<PlayerTable>().IsActive(Target(ctx))) return CommandResult.Refused("player-inactive");
        return CommandResult.Ok;
    }

    public void Execute(CommandContext ctx) => ctx.World.System<GodModeSystem>().Set(Target(ctx), On);

    int Target(CommandContext ctx) => Player == -1 ? ctx.Sender : Player;
}
