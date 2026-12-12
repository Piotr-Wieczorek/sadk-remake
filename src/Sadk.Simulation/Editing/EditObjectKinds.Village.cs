using Core.Game.Net;
using Core.Game.Village;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public static partial class EditObjectKinds
{
    sealed record BuildingToken(Building Building, Flag? Flag, int Index);

    /// <summary>
    /// The player slot of the building a token holds.
    /// </summary>
    internal static int? OwnerOf(object? token) => token is BuildingToken t ? t.Building.Owner : null;

    // a building with its entrance flag and its player's land (map-editor.md §5)
    sealed class BuildingKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Building;

        public object? Capture(World world, EntityId id)
        {
            var village = world.System<VillageSystem>();
            return village.ById(id) is { } b ? new BuildingToken(b, village.FlagForEditing(b), IndexOf(village.Buildings, b)) : null;
        }

        public void Detach(World world, object token) => world.System<VillageSystem>().DetachBuilding(((BuildingToken)token).Building);

        public void Reattach(World world, object token)
        {
            var t = (BuildingToken)token;
            world.System<VillageSystem>().ReattachBuilding(t.Building, t.Flag, t.Index);
        }
    }
}
