using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

/// <summary>
/// The world's map info (<c>NLogic::MapInfo</c>, map-format.md §4.2; the object at <c>NLogic::System + 0x2c</c>): name and size,
/// the start and chest positions, the player setup (the map's own, replaced by the match setup's for a free game:
/// <c>MapInfo::CopySetupFrom</c>), the win condition and map type, the identity, and the per-tribe initial goods and
/// sacrifices. Read from the map's first section; nothing in it is derived.
/// </summary>
public sealed partial class MapInfoState
{
    readonly MatchSlot[] slots = MatchSetup.DefaultSlots.ToArray();

    public string Name { get; private set; } = "";
    public int Width { get; private set; }
    public int Height { get; private set; }

    /// <summary>
    /// The start positions in map order (<c>+0x04</c>): start position i is player slot i's.
    /// </summary>
    public IReadOnlyList<MapPos> StartPositions { get; private set; } = Array.Empty<MapPos>();

    /// <summary>
    /// The chest candidates (<c>+0x14</c>) of a network match.
    /// </summary>
    public IReadOnlyList<MapPos> ChestPositions { get; private set; } = Array.Empty<MapPos>();

    /// <summary>
    /// The eight slots of the player setup (<c>+0x48..+0xe8</c>).
    /// </summary>
    public IReadOnlyList<MatchSlot> Slots => slots;

    /// <summary>
    /// <c>+0x1c8</c>: 0 endless, 1 destroy all enemies, 2 conquer, 3 coin, 5 the map script's quests.
    /// </summary>
    public int WinCondition { get; internal set; }

    /// <summary>
    /// <c>+0x1cc</c>: the water preset (presentation only).
    /// </summary>
    public int WaterPreset { get; private set; }

    /// <summary>
    /// <c>+0x1d0</c>: the type the match was started as.
    /// </summary>
    public int MapType { get; internal set; }

    public bool GuidValid { get; private set; }
    public byte[] Guid { get; private set; } = new byte[16];
    public bool NetworkGame { get; private set; }
    public int SaveGeneration { get; private set; } = 1;

    /// <summary>
    /// The starting stock per tribe id (<c>+0x1f8</c>, a map keyed by tribe id: ascending signed order).
    /// </summary>
    public SortedDictionary<int, IReadOnlyList<(int Good, int Amount)>> InitialGoods { get; } = new();

    /// <summary>
    /// The sacrifices per tribe id (<c>+0x204</c>).
    /// </summary>
    public SortedDictionary<int, IReadOnlyList<int>> Sacrifices { get; } = new();

    /// <summary>
    /// The map's list of starting goods for a tribe (<c>MapInfo::GetInitialGoods</c>), empty when it has none.
    /// </summary>
    public IReadOnlyList<(int Good, int Amount)> InitialGoodsFor(int tribe) =>
        InitialGoods.TryGetValue(tribe, out var list) ? list : Array.Empty<(int, int)>();

    internal void Load(S2mMap map)
    {
        var i = map.Info;
        Name = i.Name;
        Width = i.Width;
        Height = i.Height;
        StartPositions = i.StartPositions.Select(c => new MapPos(c.X, c.Y)).ToArray();
        ChestPositions = i.ChestPositions.Select(c => new MapPos(c.X, c.Y)).ToArray();
        for (int k = 0; k < slots.Length; k++)
        {
            var (tribe, colour, team, ai) = i.Players[k];
            slots[k] = new MatchSlot((SlotKind)i.PlayerController[k], tribe, colour, team, ai, i.PlayerNames[k] ?? "");
        }
        WinCondition = i.WinCondition;
        WaterPreset = i.WaterPreset;
        MapType = i.MapType;
        GuidValid = i.GuidValid;
        Guid = i.Guid.ToArray();
        NetworkGame = i.NetworkGame;
        SaveGeneration = i.SaveGeneration;
        InitialGoods.Clear();
        foreach (var (tribe, list) in i.InitialGoods) InitialGoods[tribe] = list.ToArray();
        Sacrifices.Clear();
        foreach (var (tribe, list) in i.Sacrifices) Sacrifices[tribe] = list.ToArray();
    }

    /// <summary>
    /// <c>MapInfo::CopySetupFrom</c>: the match setup's slots replace the map's.
    /// </summary>
    internal void CopySetupFrom(IReadOnlyList<MatchSlot> setup)
    {
        for (int k = 0; k < slots.Length; k++) slots[k] = k < setup.Count ? setup[k] : new MatchSlot(Colour: k);
    }

    internal void WriteState(ChecksumWriter w)
    {
        w.String(Name);
        w.Int32(StartPositions.Count);
        foreach (var p in StartPositions) { w.Int32(p.X); w.Int32(p.Y); }
        foreach (var s in slots)
        {
            w.Int32((int)s.Kind);
            w.Int32(s.Tribe);
            w.Int32(s.Colour);
            w.Int32(s.Team);
            w.Int32(s.AiLevel);
            w.String(s.Name);
        }
        w.Int32(WinCondition);
        w.Int32(MapType);
    }
}
