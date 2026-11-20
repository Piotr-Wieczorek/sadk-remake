using Core.Game.Entities;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Map;

public sealed partial class MapInfoState
{
    /// <summary>
    /// The <c>MapInfo</c> record of a save's map part (<c>NLogic::MapInfo::Store</c> S 00529db0; map-format.md §4.2): what
    /// <see cref="Load"/> read, with the slots as the match set them up (<see cref="CopySetupFrom"/>), the win condition and
    /// map type the start stored, and the save-generation number 1 that <c>GameFile_Save</c> S 005aa260 writes.
    /// </summary>
    internal void Export(MapInfo i)
    {
        i.Name = Name;
        i.Width = Width;
        i.Height = Height;
        i.StartPositions.Clear();
        i.StartPositions.AddRange(StartPositions.Select(MapPartValues.Cell));
        i.ChestPositions.Clear();
        i.ChestPositions.AddRange(ChestPositions.Select(MapPartValues.Cell));
        for (int k = 0; k < slots.Length; k++)
        {
            var s = slots[k];
            i.PlayerController[k] = (int)s.Kind;
            i.Players[k] = (s.Tribe, s.Colour, s.Team, s.AiLevel);
            i.PlayerNames[k] = s.Name;
        }
        i.WinCondition = WinCondition;
        i.WaterPreset = WaterPreset;
        i.MapType = MapType;
        i.GuidValid = GuidValid;
        i.Guid = Guid.ToArray();
        i.NetworkGame = NetworkGame;
        i.SaveGeneration = 1;
        i.InitialGoods.Clear();
        foreach (var (tribe, list) in InitialGoods) i.InitialGoods[tribe] = list.ToList();
        i.Sacrifices.Clear();
        foreach (var (tribe, list) in Sacrifices) i.Sacrifices[tribe] = list.ToList();
    }

    internal void WriteState(ChecksumWriter w)
    {
        w.String(Name);
        w.Int32(StartPositions.Count);
        foreach (var p in StartPositions) { w.Int32(p.X); w.Int32(p.Y); }
        foreach (var s in slots)
        {
            w.Int32((int)s.Kind.Shared());   // the local and the remote human alike on every machine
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
