using System.Runtime.CompilerServices;
using Core.Game.Military;
using Sadk.Engine.Simulation;

namespace SimTestTypes;

// A mod's projectile end (ProjectileEndKindTests), as a mod of owner "test" brings it.

/// <summary>
/// A mod's end 5: the cells its projectiles landed on, with their damage, kept per world.
/// </summary>
[SlotImplementation(Name)]
public sealed class MarkingEnd : ProjectileEndKind
{
    public const string Name = "test.marking";

    static readonly ConditionalWeakTable<World, List<(MapPos Cell, int Damage, int Tick, EntityId Target)>> landed = new();

    public static List<(MapPos Cell, int Damage, int Tick, EntityId Target)> Of(World world) => landed.GetOrCreateValue(world);

    public override int Id => 5;

    public override bool Land(MilitarySystem military, Projectile projectile)
    {
        Of(military.World).Add((projectile.Target.Cell, projectile.Damage, military.World.Tick, TargetOf(projectile)));
        return true;
    }
}
