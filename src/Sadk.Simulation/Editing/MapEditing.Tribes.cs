using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public sealed partial class MapEditing
{
    // ── What the map gives each tribe (map-editor.md §3.8; MapInfo +0x1f8 and +0x204, map-format.md §4.2) ────────────

    /// <summary>
    /// The goods a tribe's headquarters starts with on the map (<c>MapInfo::GetInitialGoods</c> S 005296e0), in the map's order;
    /// empty when the map has no list for the tribe.
    /// </summary>
    public IReadOnlyList<(int Good, int Amount)> InitialGoodsOf(int tribe) => Map.Info.InitialGoodsFor(tribe);

    /// <summary>
    /// The sacrifices a tribe's temples offer on the map (<c>MapInfo::GetMapSacrifices</c> S 00529720), in the map's order; empty
    /// when the map has no list for the tribe.
    /// </summary>
    public IReadOnlyList<int> SacrificesOf(int tribe) => Map.Info.Sacrifices.TryGetValue(tribe, out var list) ? list : [];

    /// <summary>
    /// Sets a tribe's starting goods inside the open edit: each good once, its amount 0 or more, in the order given, which
    /// <c>Depot::AddInitialStock</c> S 0055b020 puts them into the headquarters in. The remake's own: the original never changes
    /// a map's list but to load, reset or copy it (properties-data.md §7). False when nothing changes, when the tribe or a good
    /// is none of the registry's, when a good is there twice or an amount is below 0.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetInitialGoods(int tribe, IReadOnlyList<(int Good, int Amount)> goods)
    {
        Require();
        if (!Knows(BaseKinds.Tribe, tribe) || goods.Any(g => g.Amount < 0 || !Knows(BaseKinds.Good, g.Good))
            || goods.DistinctBy(g => g.Good).Count() != goods.Count) return false;
        var before = Map.Info.InitialGoods.GetValueOrDefault(tribe);
        if (before is not null && before.SequenceEqual(goods)) return false;
        Apply(new InitialGoodsChange(Map.Info, tribe, before, goods.ToArray()));
        return true;
    }

    /// <summary>
    /// Sets the sacrifices a tribe's temples offer, inside the open edit: each sacrifice once, in the order given, which the
    /// temple's box takes them in (<c>nMenu::InfoBoxSacrificeSelect::Update</c> S 00637340: two rows, without and with research,
    /// of 8 each, the rest dropped). The remake's own, as <see cref="SetInitialGoods"/>. False
    /// when nothing changes, when the tribe or a sacrifice is none of the registry's or a sacrifice is there twice.
    /// </summary>
    [ModApi(Since = "0.3")]
    public bool SetSacrifices(int tribe, IReadOnlyList<int> sacrifices)
    {
        Require();
        if (!Knows(BaseKinds.Tribe, tribe) || sacrifices.Any(s => !Knows(BaseKinds.Sacrifice, s))
            || sacrifices.Distinct().Count() != sacrifices.Count) return false;
        var before = Map.Info.Sacrifices.GetValueOrDefault(tribe);
        if (before is not null && before.SequenceEqual(sacrifices)) return false;
        Apply(new SacrificesChange(Map.Info, tribe, before, sacrifices.ToArray()));
        return true;
    }

    bool Knows(string kind, int id) => World.Registry is { } r && r.TryGetById(kind, id, out _);

    sealed class InitialGoodsChange(Map.MapInfoState info, int tribe, IReadOnlyList<(int Good, int Amount)>? before,
        IReadOnlyList<(int Good, int Amount)> after) : IEditChange
    {
        public void Undo(World world) => info.SetInitialGoods(tribe, before);

        public void Redo(World world) => info.SetInitialGoods(tribe, after);

        public long Bytes => 64 + ((before?.Count ?? 0) + after.Count) * 8L;
    }

    sealed class SacrificesChange(Map.MapInfoState info, int tribe, IReadOnlyList<int>? before, IReadOnlyList<int> after) : IEditChange
    {
        public void Undo(World world) => info.SetSacrifices(tribe, before);

        public void Redo(World world) => info.SetSacrifices(tribe, after);

        public long Bytes => 64 + ((before?.Count ?? 0) + after.Count) * 4L;
    }
}
