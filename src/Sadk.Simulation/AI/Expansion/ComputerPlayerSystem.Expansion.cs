using Core.Game.AI.Expansion;
using Core.Game.Map;
using Sadk.Engine.Simulation;

namespace Core.Game.AI;

/// <remarks>
/// <para>
/// The shared grids of the computer players (ai-player.md §2.2, §4): the resource map (NAI::System+0x84), the low-res
/// resource map (+0x88) and the eight military maps (+0x30), read 2026-10-16.
/// </para>
/// </remarks>
public sealed partial class ComputerPlayerSystem
{
    MilitaryMap[] militaryMaps = Array.Empty<MilitaryMap>();
    int[] cellData = Array.Empty<int>();

    /// <summary>
    /// +0x70 / +0x74: the size of <see cref="CellData"/>, <c>LowResPosition(mapWidth + 7, mapHeight + 7)</c> (S 00589aa0: each
    /// coordinate divided by 8, signed).
    /// </summary>
    public int GridWidth { get; private set; }

    /// <inheritdoc cref="GridWidth"/>
    public int GridHeight { get; private set; }

    /// <summary>
    /// +0x60: a dword per 8 x 8 cell block, sized and zero-filled by <c>ResizeForMapSize</c> S 00582120 and <c>Load</c>
    /// S 005821f0. No function of the binary reads it (its only users in the mapping's decompilation are the ctor S 00581e30,
    /// <c>Reset</c> S 00581d40, the dtor S 00581ff0 and those two), and the save does not hold it.
    /// </summary>
    public IReadOnlyList<int> CellData => cellData;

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
    /// <c>NAI::System::RefreshPlayersAndResourceMap</c> S 00581960 [known]: every active computer player, in slot order, reads its
    /// continents again (<see cref="AiPlayer.Refresh"/>, S 005830d0), then the resource map is filled whole
    /// (<c>ResourceMap::RebuildAll</c> S 00588330; the low-res map is left to its steps). The map scripts call it after a blocking
    /// doodad rebuilt the continents (<c>logic.map_createDoodad</c> S 005ad880, <c>logic.map_removeDoodads</c> S 005af910).
    /// </summary>
    public void RefreshPlayersAndResourceMap()
    {
        foreach (var p in players)
            if (p.Active) p.Refresh();
        ResourceMap.RebuildAll(this);
    }

    /// <summary>
    /// <c>NAI::System::CreatePlayers</c> S 00581830: the eight military maps (unsized, cursor (−1, −1)) and the two resource maps.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void StartShared()
    {
        militaryMaps = Enumerable.Range(0, PlayerTable.SlotCount).Select(i => new MilitaryMap(i)).ToArray();
        ResourceMap = new ResourceMap();
        LowResResourceMap = new LowResResourceMap();
    }

    /// <summary>
    /// <c>NAI::System::ResizeForMapSize</c> S 00582120 [known]: the grid size and <see cref="CellData"/> (zeros), the resource map
    /// sized and filled whole, the low-res resource map sized and filled, the eight military maps sized (zero elements). Its only
    /// caller <c>Game_LoadWorldFromDescriptor</c> S 005ac770 runs it after <c>nGame_File_load</c> (whose
    /// <c>GameFile_FinishLoad</c> S 005aa1b0 has run the whole <c>NLogic::System::PostLoad</c> S 005273d0 and
    /// <c>LoadMapEnvData</c>), for the new-game map types only (<c>MapType_IsDataDirS2mMap</c>), right before
    /// <c>Game_CreatePlayersFromDescriptor</c> S 005abb60: here the first step of <see cref="WorldBuildPhase.NewGame"/>, before
    /// the player table's. A save restores the grids from the AI section instead (<c>NAI::System::Load</c> S 005821f0,
    /// <see cref="Load(SaveReader, SaveLoad)"/>).
    /// </summary>
    public override void Build(WorldBuildPhase phase, WorldBuild build)
    {
        if (phase != WorldBuildPhase.NewGame) return;
        ResizeForMapSize();
    }

    void ResizeForMapSize()
    {
        var map = Map;
        ResizeCellData();
        ResourceMap.ResizeForMap(map.Width, map.Height);
        ResourceMap.RebuildAll(this);
        LowResResourceMap.ResizeForMap(ResourceMap);
        LowResResourceMap.RebuildAll(ResourceMap);
        foreach (var m in militaryMaps) m.InitForMapSize(map.Width, map.Height);
    }

    /// <summary>
    /// The grid part shared by S 00582120 and S 005821f0: <c>LowResPosition(w + 7, h + 7)</c> as the size, the vector resized
    /// with zeros.
    /// [decision: closed — the player's activation, deactivation and load call it in the original's order (AiPlayer.Activate, Deactivate, Load)]
    /// </summary>
    void ResizeCellData()
    {
        var map = Map;
        GridWidth = (map.Width + 7) / 8;
        GridHeight = (map.Height + 7) / 8;
        Array.Resize(ref cellData, GridWidth * GridHeight);
    }

    /// <summary>
    /// <c>MilitaryMap::UpdateStep</c> S 00586bb0 of an active slot.
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void StepMilitaryMap(int slot)
    {
        if (slot < militaryMaps.Length) militaryMaps[slot].UpdateStep(this);
    }

    /// <summary>
    /// The tail of <c>NAI::System::Tick</c> S 00581a30: when the resource map is initialised, its step, and one low-res resource
    /// cell when <c>(cellsPerStep · tick) &amp; 15 == 0</c> (unsigned).
    /// [decision: closed — a step of the computer player's tasks in the original's order; a mod wraps or replaces the task by its name (ai.task)]
    /// </summary>
    void StepResourceMaps()
    {
        if (!ResourceMap.Initialized) return;
        ResourceMap.UpdateStep(this);
        if ((unchecked((uint)ResourceMap.CellsPerStep * AiTick) & 15u) == 0) LowResResourceMap.UpdateStep(ResourceMap);
    }
}
