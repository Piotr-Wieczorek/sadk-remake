namespace Core.Game.Village;

/// <remarks>
/// <para>
/// What the map script's bindings read of the village beyond the other partial files (MapScript/LogicLibrary.Village.cs).
/// </para>
/// </remarks>
public sealed partial class VillageSystem
{
    /// <summary>
    /// +0xa0: the buildings whose type has working mode 9 (sacrifice), in insertion order
    /// (<c>logic.vi_isSacrificeBuildingAtContinent</c> S 005b0970 walks it).
    /// </summary>
    public IReadOnlyList<Building> SacrificeBuildings => sacrificeBuildings;
}
