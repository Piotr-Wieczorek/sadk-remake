using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Sacrifices;

/// <remarks>
/// <para>
/// Research (quests-sacrifices-stats.md §3.2.10; game-commands.md §3.4 0x20027, 0x20028), read in Ghidra 2026-10-16:
/// VillageSacrifice::GetResearchState S 005610c0, SacrificeResearch::Start S 0065fae0, Update S 0065ff00, Complete S
/// 0065fde0, Cancel S 0065fbd0, the link S 0053be10 and unlink S 0053be30, the executors S 00782700 and S 007827a0.
/// </para>
/// </remarks>
public sealed partial class SacrificeSystem
{
    /// <summary>
    /// <c>VillageSacrifice::GetResearchState(defId)</c> S 005610c0 for the building's owner: the rule <c>sacrifice.research</c>
    /// (<see cref="ResearchRule"/>; the base game's <see cref="CoreGameSacrificeResearch"/> gives the original's states,
    /// §3.2.10): 2 the definition needs no research, 1 the owner's research runs (any definition, any building), 3 already
    /// researched, 0 can be started. A definition the registry lacks gives 2; the rule is not asked then.
    /// </summary>
    public int ResearchState(Building b, int defId)
    {
        if (Definition(defId) is not { } entry) return 2;
        var research = players[b.Owner].Research;
        return ResearchRule.ResearchState(new SacrificeResearchQuery(b.Id, b.Owner, entry, DefOf(entry))
        {
            ResearchRunning = research.Running,
            Researched = research.Researched.ContainsKey(defId),
        });
    }

    /// <summary>
    /// <c>SacrificeResearch::Start(defId, building)</c> S 0065fae0 on the owner's research (no test of its own: command 0x20027
    /// only refuses a research already running at this building, so one running elsewhere is overwritten without its cancel
    /// callback, and its old building keeps a stale reference): the definition, <c>running</c>, the start tick, the link both ways
    /// (<c>Building_LinkSacrificeResearch</c> S 0053be10: the building's reference takes the research's player index, the
    /// research the building), the "research started" callback. Research costs no goods.
    /// </summary>
    public void StartResearch(Building b, int defId)
    {
        var research = players[b.Owner].Research;
        research.Definition = Definition(defId);
        research.Running = true;
        research.StartTick = World.Tick;
        b.Sacrifice.ResearchRef = research.PlayerIndex;
        research.Building = b.Id;
        World.Emit(new SacrificeState(b.Id, SacrificeStateKind.ResearchStarted) { Definition = research.Definition, Owner = b.Owner });
    }

    /// <summary>
    /// <c>SacrificeResearch::Update</c> S 0065ff00: a running research whose <c>u32(tick − start) &gt;= u32(researchDuration)</c>
    /// completes (<c>ai::logic::SacrificeResearch::Complete</c> S 0065fde0): <c>!Sacrifice Researched</c> (type 4, the definition's
    /// name, at the building) to the building's owner; <c>{id, tick}</c> into <c>researched</c> (a unique insert); the "research
    /// ended" callback; <c>running</c> false; the unlink.
    /// [decision: closed — a step of the sacrifices' tick; a research starts and ends through StartResearch and CancelResearch]
    /// </summary>
    void UpdateResearch(SacrificePlayerData record)
    {
        var research = record.Research;
        if (!research.Running || research.Def is not { } def) return;
        if (unchecked((uint)(World.Tick - research.StartTick)) < unchecked((uint)def.ResearchDuration)) return;
        var b = BuildingOf(research.Building);
        if (b is not null)
            World.Emit(new MessagePosted(b.Owner, "!Sacrifice Researched", MessageType, b.Cell) { Args = new[] { def.Name } });
        research.Researched.TryAdd(research.Definition!.Id, World.Tick);
        World.Emit(new SacrificeState(research.Building, SacrificeStateKind.ResearchEnded) { Definition = research.Definition, Owner = b?.Owner ?? -1 });
        research.Running = false;
        UnlinkResearch(b, research);
    }

    /// <summary>
    /// <c>ai::logic::SacrificeResearch::Cancel</c> S 0065fbd0 (command 0x20028 when the owner's research runs, whichever sacrifice
    /// building the command names): the "research ended" callback, <c>running</c> false, the unlink. Nothing is recorded.
    /// </summary>
    public void CancelResearch(int player)
    {
        var research = players[player].Research;
        var b = BuildingOf(research.Building);
        World.Emit(new SacrificeState(research.Building, SacrificeStateKind.ResearchEnded) { Definition = research.Definition, Owner = player });
        research.Running = false;
        UnlinkResearch(b, research);
    }

    /// <summary>
    /// <c>Building_UnlinkSacrificeResearch(building, research)</c> S 0053be30: the building's research reference cleared, then the
    /// research's building and its <c>running</c> byte (<c>SacrificeResearch::ClearBuilding</c> S 0065fa60).
    /// [decision: closed — the link's both sides in one step of CancelResearch, the completion and the building's removal]
    /// </summary>
    static void UnlinkResearch(Building? b, SacrificeResearch research)
    {
        if (b is not null) b.Sacrifice.ResearchRef = -1;
        research.Building = EntityId.None;
        research.Running = false;
    }
}
