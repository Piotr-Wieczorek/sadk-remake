using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.AI.Economy;

/// <summary>
/// <c>NAI::LockSmith</c> (ai-player.md §3.9, §3.16; <c>Update</c> S 0058d130, read 2026-10-16): keeps the tribe's worker tool
/// (<c>workerToolGoodId</c>, +0xbc) in stock and hands out the free tool.
/// </summary>
public sealed class LockSmith
{
    readonly AiPlayer player;

    internal LockSmith(AiPlayer player) => this.player = player;

    public bool Active { get; internal set; }

    /// <summary>
    /// +0x10: the Unique of its tool need (value at +0x18/+0x1c), set at the first shortage and kept while the player is active;
    /// <see cref="Deactivate"/> resets it.
    /// </summary>
    public EntityId NeedId { get; private set; } = EntityId.None;

    /// <summary>
    /// <c>LockSmith::ResetUnique18_Deactivate</c> S 0058d0b0 (from <c>Player::Deactivate</c> S 005839a0): the need's Unique
    /// (+0x18/+0x1c) set to −1, the active byte cleared. The need itself is removed by <c>Player::Deactivate</c> with the
    /// player's other needs.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    internal void Deactivate()
    {
        NeedId = EntityId.None;
        Active = false;
    }

    /// <summary>
    /// S 0058d130 (every 337 ticks; nothing while need creation is at stage 1). With the tool stock (the player's first stock)
    /// below 20: the tool need is made once (one Unique), or, when it exists, the building of the production that serves it is
    /// switched on (<c>GetNeedBuilding</c> S 0058d0c0). At 20 or more that building is switched off when it is finished. Then,
    /// with a tool stock of exactly 0, one tool is added to the output stock (Depot +0x28) of the player's first completed
    /// depot-list building (<see cref="VillageSystem.FindCompletedDepotOf"/>; <c>NLogic::Stock::AddOne</c>): the free tool of
    /// §3.16. [deviation: crash] S 0058d130: the original resolves a need that no longer exists unchecked; here it counts as no
    /// building.
    /// </summary>
    public void Update()
    {
        if (player.NeedCreation.Stage == 1) return;
        int tool = player.ToolGood;
        if (player.Stock(tool) < player.Limits.FreeToolStock)
        {
            if (!NeedId.IsValid) NeedId = player.AddNeed(tool).Id;
            else if (NeedProducer() is { } v && !v.Production.Enabled) player.Village.SetProductionEnabled(v, true);
        }
        else if (NeedProducer() is { } v && v.Finished && v.Production.Enabled) player.Village.SetProductionEnabled(v, false);
        if (player.Stock(tool) == 0 && player.Village.FindCompletedDepotOf(player.Slot) is { } depot && player.Tribe?.WorkerToolGood?.Entry is { } entry)
        {
            depot.OutputStock.AddOne(entry);
            player.World.Emit(new BuildingStockChanged(depot.Id));
        }
    }

    /// <summary>
    /// <c>LockSmith::GetNeedBuilding</c> S 0058d0c0: the village building of the production linked to the tool need.
    /// </summary>
    public Building? NeedProducer()
    {
        var need = player.NeedsA.GetValueOrDefault(NeedId) ?? player.NeedsB.GetValueOrDefault(NeedId);
        return need?.Production?.Building?.Village;
    }

    /// <summary>
    /// <c>LockSmith::Store</c> S 0058d000: the tag <c>AI LockSmith</c> v0, active, the need's Unique.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Save(SaveWriter w)
    {
        w.Section("AI LockSmith", 0);
        w.Bool(Active);
        w.Unique(NeedId);
    }

    /// <summary>
    /// <c>LockSmith::Load</c> S 0058d040.
    /// [decision: closed — the computer player's save, written and read whole by its system in the original's section order; a mod keeps its own state in its own saved fields]
    /// </summary>
    internal void Load(SaveReader r)
    {
        r.Section("AI LockSmith", 0);
        Active = r.Bool();
        NeedId = r.Unique();
    }
}
