using System.Runtime.CompilerServices;
using Core.Game.Chests;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's chest content (ChestContentKindTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's content 3: the chests it opened, with their owners and ticks, kept per world.
/// </summary>
[SlotImplementation(Name)]
public sealed class TreasureContent : ChestContentKind
{
    public const string Name = "test.treasure";

    static readonly ConditionalWeakTable<World, List<(EntityId Chest, int Owner, uint Number, int Tick)>> opened = new();

    public static List<(EntityId Chest, int Owner, uint Number, int Tick)> Of(World world) => opened.GetOrCreateValue(world);

    public override int Id => 3;

    public override void Open(in ChestOpenedQuery query) =>
        Of(query.Chests.World).Add((query.Chest.Id, query.Chest.Owner, query.Chest.ChestId, query.Chests.World.Tick));
}
