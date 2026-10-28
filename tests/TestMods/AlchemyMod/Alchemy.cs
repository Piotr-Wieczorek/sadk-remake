using Core.Game;
using Core.Game.Map;
using Core.Game.Sacrifices;
using Sadk.Engine.Simulation;

namespace Alchemy;

/// <summary>
/// The Blessing of mineral alchemy: when the sacrifice starts, every cell of the owner's territory gets back the ground
/// resource the map gave it (a depleted cell too).
/// </summary>
[SacrificeEffect("alchemy.restoreDeposits")]
public sealed class RestoreDeposits : NamedSacrificeEffect
{
    public override void Fire(in SacrificeEffectContext c) => c.World.System<MapCapacity>().RestoreTerritoryOf(c.Owner);
}

/// <summary>
/// The map's own ground resources, recorded when a new match starts and kept in the save (a save holds only the current
/// ones).
/// </summary>
[SimSystem("alchemy.capacity", After = "core.game.sacrifices", Before = "core.game.spawns")]
public sealed class MapCapacity : GameSystem, ISaveSection
{
    CellResource[] capacity = Array.Empty<CellResource>();

    MapSystem Map => World.System<MapSystem>();

    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase != WorldBuildPhase.NewGame) return;
        var map = Map;
        capacity = new CellResource[map.Width * map.Height];
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
                capacity[y * map.Width + x] = map.ResourceAt(new MapPos(x, y));
    }

    /// <summary>
    /// Every cell the player owns whose resource the map had and that is no longer what the map had.
    /// </summary>
    public void RestoreTerritoryOf(int player)
    {
        var map = Map;
        var changes = new List<(MapPos, CellResource)>();
        for (int y = 0; y < map.Height; y++)
            for (int x = 0; x < map.Width; x++)
            {
                var cell = new MapPos(x, y);
                var full = capacity[y * map.Width + x];
                if (full.Type != -1 && map.TerritoryAt(cell) == player && map.ResourceAt(cell) != full) changes.Add((cell, full));
            }
        map.ChangeResources(changes);
    }

    public void Save(SaveWriter w)
    {
        w.Int32(capacity.Length);
        foreach (var r in capacity)
        {
            w.Int32(r.Amount);
            w.Int32(r.Type);
        }
    }

    public void Load(SaveReader r, SaveLoad load)
    {
        capacity = new CellResource[r.Int32()];
        for (int i = 0; i < capacity.Length; i++) capacity[i] = new CellResource(r.Int32(), r.Int32());
    }

    public override void WriteState(ChecksumWriter w)
    {
        foreach (var r in capacity)
        {
            w.Int32(r.Amount);
            w.Int32(r.Type);
        }
    }
}
