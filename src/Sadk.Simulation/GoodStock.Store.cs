using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game;

/// <remarks>
/// <para>
/// The goods stock's serialisation (players-victory.md §7), in one place: the save record, the load and the checksum
/// part.
/// </para>
/// </remarks>
public sealed partial class GoodStock
{
    /// <summary>
    /// The player's stock as the original's <c>NLogic::Stock</c> record (<c>Stock::Store</c> S 00539850, logic-core.md §7): the
    /// tag <c>Stock</c> v1, the load flag, the entry count, each good id and count in ascending id order. The remake's player
    /// stock has no load flag and writes 0; the original's <c>Player::Load</c> S 005be500 sets the flag of both player stocks
    /// before it reads them, so a save the original writes after a load carries 1 there (no reader depends on it).
    /// </summary>
    public void Save(SaveWriter w)
    {
        w.Section("Stock", 1);
        w.Bool(false);
        w.Count(goods.Count);
        foreach (var (good, n) in goods)
        {
            w.Int32(good);
            w.Int32(n);
        }
    }

    /// <summary>
    /// <c>Stock::Load</c> S 00539fa0 into an emptied stock: the units are added one by one, so <see cref="TotalUnits"/> is the
    /// sum of the counts. Version 0 carried one more u32 (discarded). A good the remake wrote by its key (a mod's good without
    /// an original id) cannot be held by the player's stock, which counts by original id: it is reported and skipped.
    /// </summary>
    public void Load(SaveReader r, SaveLoad load)
    {
        int v = r.Section("Stock", 0, 1);
        goods.Clear();
        TotalUnits = 0;
        ChangeStamp = 0;
        r.Bool();
        if (v < 1) r.UInt32();
        int n = r.Count(8);
        for (int i = 0; i < n; i++)
        {
            int good = r.EntryId(out string? key);
            int count = r.Int32();
            if (key is not null) load.Warn($"a player stock holds the good '{key}', which has no original id: skipped");
            else Add(good, count);
        }
    }

    /// <summary>
    /// The contents in canonical form (the remake's: the count, the pairs in good order, the total; the original's
    /// <c>Stock::StoreContents</c> S 00539910 is not settled byte for byte).
    /// </summary>
    public void WriteChecksum(ChecksumWriter w)
    {
        w.Int32(goods.Count);
        foreach (var (good, n) in goods) { w.Int32(good); w.Int32(n); }
        w.Int32(TotalUnits);
    }
}
