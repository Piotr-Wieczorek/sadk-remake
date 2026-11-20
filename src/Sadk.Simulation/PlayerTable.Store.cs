using Sadk.Engine.Simulation;

namespace Core.Game;

/// <summary>
/// The player table's section, the first of the logic part (<c>GameFile_SaveLogic</c> S 005a9ec0 item 2; players-victory.md
/// §7). The original has no post-load step for it; the remake's post-load only announces the loaded players.
/// </summary>
[SaveSection(SavePart.Logic)]
public sealed partial class PlayerTable : ISaveSection
{
    /// <summary>
    /// <c>PlayerTable::Store</c> S 005bde00: the tag <c>PlayerSystem</c> v0, the neutral player's initialised bool, then per
    /// slot 0..7 −1 for an inactive slot, else the slot index and the player's record (<see cref="Player.Save"/>). The neutral
    /// player is not written. Each player's messages come from the save adapter of the save being written
    /// (<see cref="World.SavingMessages"/>, sim-boundary.md §7).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("PlayerSystem", 0);
        w.Bool(NeutralInitialized);
        for (int i = 0; i < SlotCount; i++)
        {
            if (!players[i].Active)
            {
                w.Int32(-1);
                continue;
            }
            w.Int32(i);
            players[i].Save(w, World.SavingMessages?.MessagesOf(i));
        }
    }

    /// <summary>
    /// <c>PlayerTable::Load</c> S 005be1b0: every slot and the neutral player reset, the initialised bool, then eight records,
    /// each loaded into the slot its stored index names (not the loop position); last the neutral player rebuilt
    /// (<c>InitNeutralPlayer</c> S 005be010), which does not touch the loaded bool.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        r.Section("PlayerSystem", 0);
        foreach (var p in players) p.ResetForLoad();
        Neutral.ResetForLoad();
        bool neutralInitialized = r.Bool();
        for (int n = 0; n < SlotCount; n++)
        {
            int index = r.Int32();
            if (index == -1) continue;
            if (!IsSlot(index)) throw r.Fail($"a player record for slot {index}");
            players[index].Load(r, load);
        }
        InitNeutral();
        NeutralInitialized = neutralInitialized;
    }

    /// <summary>
    /// The players a new game announces in its <see cref="WorldBuildPhase.NewGame"/> phase, which a load skips: every active
    /// player in slot order with its loaded name, kind, tribe, colour and team (<see cref="PlayerAdded"/>). The per-player
    /// caches the original rebuilds after a load (the building counts at the player's update phase 1, the lock maps by the map
    /// script's <c>onLoaded</c>, players-victory.md §7) are not kept by the remake's player. Then each active player's loaded
    /// message list (<see cref="MessagesLoaded"/>, sim-boundary.md §9), from which the presentation restores its list.
    /// </summary>
    public void PostLoad(SaveLoad load)
    {
        foreach (var p in players)
            if (p.Active) World.Emit(new PlayerAdded(p.Slot, p.Name, p.NameIsKey, p.Kind, p.Tribe, p.ColorIndex, p.Team));
        foreach (var p in players)
            if (p.Active) World.Emit(new MessagesLoaded(p.Slot, p.LoadedMessages));
    }

    /// <inheritdoc/>
    public override int ChecksumOrder => 2;

    /// <summary>
    /// The original's frame (<c>PlayerTable::StoreChecksum</c> S 005bde70): per slot −1 when inactive, else the index and
    /// the player's checksum fields.
    /// </summary>
    public override void WriteChecksum(ChecksumWriter w)
    {
        foreach (var p in players)
        {
            if (!p.Active) { w.Int32(-1); continue; }
            w.Int32(p.Index);
            p.WriteChecksum(w);
        }
    }

    public override void WriteState(ChecksumWriter w)
    {
        w.Bool(NeutralInitialized);
        foreach (var p in players)
        {
            if (!p.Active) { w.Int32(-1); continue; }
            w.Int32(p.Index);
            p.WriteState(w);
        }
    }
}
