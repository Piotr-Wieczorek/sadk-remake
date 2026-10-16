using Core.Game.AI;
using Sadk.Engine.Simulation;

namespace Core.Game;

// The shared grids of the computer players (ai-player.md §2.2, §4): the resource map (NAI::System+0x84), the low-res resource
// map (+0x88) and the eight military maps (+0x30), read 2026-10-16.
public sealed partial class ComputerPlayerSystem
{
    MilitaryMap[] militaryMaps = Array.Empty<MilitaryMap>();

    /// <summary>
    /// +0x84: the shared 4 x 4 resource grid.
    /// </summary>
    public ResourceMap ResourceMap { get; private set; } = new();

    /// <summary>
    /// +0x88: the shared 16 x 16 merged resource grid.
    /// </summary>
    public LowResResourceMap LowResResourceMap { get; private set; } = new();

    /// <summary>
    /// +0x30: the military map of every slot (<c>System::GetMilitaryMap(slot)</c>).
    /// </summary>
    public IReadOnlyList<MilitaryMap> MilitaryMaps => militaryMaps;

    /// <summary>
    /// <c>NAI::System::CreatePlayers</c> S 00581830: the eight military maps (unsized, cursor (−1, −1)) and the two resource maps.
    /// </summary>
    partial void StartShared()
    {
        militaryMaps = Enumerable.Range(0, PlayerTable.SlotCount).Select(i => new MilitaryMap(i)).ToArray();
        ResourceMap = new ResourceMap();
        LowResResourceMap = new LowResResourceMap();
    }

    /// <summary>
    /// The map's load: <c>NAI::System::ResizeForMapSize</c> S 00582120 (from the map loader <c>SP_LoadMapFile_Orchestrator</c>
    /// S 005ac770): the resource map sized and filled whole, the low-res resource map sized and filled, the eight military maps
    /// sized (zero elements). Run here in the post-load step, after the resources have filled the deposit layer [inferred: the
    /// loader's order relative to the resources' post-load was not re-read].
    /// </summary>
    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase != WorldBuildPhase.PostLoad) return;
        var map = Map;
        ResourceMap.ResizeForMap(map.Width, map.Height);
        ResourceMap.RebuildAll(this);
        LowResResourceMap.ResizeForMap(ResourceMap);
        LowResResourceMap.RebuildAll(ResourceMap);
        foreach (var m in militaryMaps) m.InitForMapSize(map.Width, map.Height);
    }

    /// <summary>
    /// <c>MilitaryMap::UpdateStep</c> S 00586bb0 of an active slot.
    /// </summary>
    partial void StepMilitaryMap(int slot)
    {
        if (slot < militaryMaps.Length) militaryMaps[slot].UpdateStep(this);
    }

    /// <summary>
    /// The tail of <c>NAI::System::Tick</c> S 00581a30: when the resource map is initialised, its step, and one low-res resource
    /// cell when <c>(cellsPerStep · tick) &amp; 15 == 0</c> (unsigned).
    /// </summary>
    partial void StepResourceMaps()
    {
        if (!ResourceMap.Initialized) return;
        ResourceMap.UpdateStep(this);
        if ((unchecked((uint)ResourceMap.CellsPerStep * AiTick) & 15u) == 0) LowResResourceMap.UpdateStep(ResourceMap);
    }

    partial void WriteMilitaryMap(ChecksumWriter w, int slot)
    {
        if (slot < militaryMaps.Length) militaryMaps[slot].Write(w);
    }

    partial void WriteResourceMaps(ChecksumWriter w)
    {
        ResourceMap.Write(w);
        LowResResourceMap.Write(w);
    }
}
