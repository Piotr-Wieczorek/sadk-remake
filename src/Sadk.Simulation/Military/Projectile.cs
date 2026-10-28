using Core.Game.Settlers;
using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// <c>ai::military::MilitaryProjectile</c> (0xd8, S 00572b80; military.md §2.7, §3.7): an arrow, bolt, sling stone or catapult
/// stone in the air.
/// </summary>
[ModApi]
public sealed partial class Projectile
{
    internal Projectile(EntityId id) => Id = id;

    /// <summary>
    /// <c>+0x00</c>.
    /// </summary>
    public EntityId Id { get; }

    /// <summary>
    /// <c>+0x10</c>: 0 arrow, 1 catapult stone, 2 bolt, 3 sling stone.
    /// </summary>
    public int Type { get; internal set; }

    /// <summary>
    /// <c>+0x14</c>.
    /// </summary>
    public int FlightTicks { get; internal set; }

    /// <summary>
    /// <c>+0x18</c>.
    /// </summary>
    public int ElapsedTicks { get; internal set; }

    /// <summary>
    /// <c>+0x20</c>: where it lands.
    /// </summary>
    public ProjectileOwner Target { get; } = new();

    /// <summary>
    /// <c>+0x78</c>: who shot it.
    /// </summary>
    public ProjectileOwner Source { get; } = new();

    /// <summary>
    /// <c>+0xd0</c>: the damage, taken when shot.
    /// </summary>
    public int Damage { get; internal set; }
}

/// <summary>
/// <c>ProjectileOwner</c> (0x54): kind 0 soldier, 1 building, else a position; the references, the cell (<c>+0x48</c>) and the
/// player (<c>+0x50</c>, the kill credit).
/// </summary>
[ModApi]
public sealed partial class ProjectileOwner
{
    public int Kind { get; internal set; } = 2;
    public EntityId Building { get; internal set; } = EntityId.None;
    public EntityId Settler { get; internal set; } = EntityId.None;
    public MapPos Cell { get; internal set; } = MapPos.None;
    public int Player { get; internal set; } = -1;
}
