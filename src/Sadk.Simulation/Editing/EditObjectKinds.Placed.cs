using Core.Game.Chests;
using Core.Game.Navy;
using Sadk.Engine.Simulation;

namespace Core.Game.Editing;

public static partial class EditObjectKinds
{
    sealed record ChestToken(Chest Chest, int Index);

    sealed class ChestKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Chest;

        public object? Capture(World world, EntityId id)
        {
            var system = world.System<ChestSystem>();
            return system.ById(id) is { } c ? new ChestToken(c, IndexOf(system.Chests, c)) : null;
        }

        public void Detach(World world, object token) => world.System<ChestSystem>().DetachChest(((ChestToken)token).Chest);

        public void Reattach(World world, object token) =>
            world.System<ChestSystem>().ReattachChest(((ChestToken)token).Chest, ((ChestToken)token).Index);
    }

    sealed record ShipToken(Ship Ship, int Index);

    sealed class ShipKind : IEditObjectKind
    {
        public EntityKind Kind => EntityKind.Ship;

        public object? Capture(World world, EntityId id)
        {
            var navy = world.System<NavySystem>();
            return navy.ShipById(id) is { } s ? new ShipToken(s, IndexOf(navy.Ships, s)) : null;
        }

        public void Detach(World world, object token) => world.System<NavySystem>().DetachShip(((ShipToken)token).Ship);

        public void Reattach(World world, object token) =>
            world.System<NavySystem>().ReattachShip(((ShipToken)token).Ship, ((ShipToken)token).Index);
    }
}
