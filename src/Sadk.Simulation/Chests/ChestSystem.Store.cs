using Sadk.Engine.Simulation;

namespace Core.Game.Chests;

/// <summary>
/// The chests' section, the last of the logic part, after the sacrifices' (<c>GameFile_SaveLogic</c> S 005a9ec0 item 13;
/// quests-sacrifices-stats.md §7, save-format.md §13).
/// </summary>
[SaveSection(SavePart.Logic, After = "core.game.sacrifices")]
public sealed partial class ChestSystem : ISaveSection
{
    /// <summary>
    /// <c>LogicChestSystem::Save</c> S 0052d200: the tag <c>Logic ChestSystem</c> v1, initialised, the chests (<c>SaveChests</c>
    /// S 0052d190: the count, then each chest's record, <see cref="SaveChest"/>), enabled.
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Logic ChestSystem", 1);
        w.Bool(Initialized);
        w.Count(chests.Count);
        foreach (var c in chests) SaveChest(w, c);
        w.Bool(Enabled);
    }

    /// <summary>
    /// <c>LogicChest::Store</c> S 00539360: the tag <c>Logic Chest</c> v0, the unique id, the cell, the owner, the content kind,
    /// for kind 1 (a content that holds goods, <see cref="IChestContent.HoldsGoods"/>) the good and its count, else the chest
    /// number, then the open progress.
    /// </summary>
    void SaveChest(SaveWriter w, Chest c)
    {
        w.Section("Logic Chest", 0);
        w.Unique(c.Id);
        w.Cell(c.Cell);
        w.Int32(c.Owner);
        w.Int32(c.ContentKind);
        if (ContentOf(c.ContentKind)?.HoldsGoods == true)
        {
            w.Int32(c.GoodId);
            w.Int32(c.GoodCount);
        }
        else w.UInt32(c.ChestId);
        w.Int32(c.OpenProgress);
    }

    /// <summary>
    /// <c>LogicChestSystem::Load</c> S 0052d600: the chests dropped (<c>Reset</c> S 0052d360 when initialised: "chest removed" for each, last first), initialised, the chests
    /// (<c>LoadChests</c> S 0052d460: each a default chest, ctor S 005394a0, filled by <c>LogicChest::Load</c> S 005393e0, the
    /// mirror of the store; no unique id assigned and no grid bit set, the map's saved grid holds it), and <c>enabled</c> from
    /// version 1. The "chest added" events follow in the post-load (<see cref="Build"/>).
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        // Reset S 0052d360, only when initialised: "chest removed" (NotifyChestRemoved S 00531c20) for each chest, last first
        if (Initialized)
            for (int i = chests.Count - 1; i >= 0; i--) World.Emit(chests[i].Removed(RemoveReason.Removed));
        chests.Clear();
        byId.Clear();
        int v = r.Section("Logic ChestSystem", 0, 1);
        Initialized = r.Bool();
        int n = r.Count(48);
        for (int i = 0; i < n; i++)
        {
            r.Section("Logic Chest", 0);
            var c = new Chest { Id = r.Unique(), Cell = r.Cell() };
            c.FinePos = c.Cell.SampleVertex;
            c.Owner = r.Int32();
            c.ContentKind = r.Int32();
            var content = ContentOf(c.ContentKind) ?? throw r.Fail($"a chest of content kind {c.ContentKind}, which no mod of the match registers");
            if (content.HoldsGoods)
            {
                c.GoodId = r.Int32();
                c.GoodCount = r.Int32();
            }
            else c.ChestId = r.UInt32();
            c.OpenProgress = r.Int32();
            chests.Add(c);
            if (!byId.TryAdd(c.Id, c)) load.Warn($"the save has two chests with the id {c.Id.Value}");
        }
        if (v >= 1) Enabled = r.Bool();
    }
}
