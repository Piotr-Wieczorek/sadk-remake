using Sadk.Engine;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// The names of the projectile ends (<see cref="IProjectileEnd"/>): the registry and the base game's three, the original's
/// target kinds of a <c>ProjectileOwner</c> under their numbers 0..2 (<c>MilitaryProjectile::Update</c> S 00572fa0).
/// </summary>
[ModApi(Since = "0.4")]
public static class ProjectileEndNames
{
    /// <summary>
    /// The registry of the projectile ends.
    /// </summary>
    public const string Registry = "military.projectileEnd";

    /// <summary>
    /// 0: a soldier takes the damage, another settler is killed (<see cref="StrikeRules.TakeDamage"/>,
    /// <see cref="StrikeRules.HitSettler"/>).
    /// </summary>
    public const string Settler = "military.projectileEnd.settler";

    /// <summary>
    /// 1: a building takes the catapult's hit (<see cref="Catapults.OnCatapultHit"/>).
    /// </summary>
    public const string Building = "military.projectileEnd.building";

    /// <summary>
    /// 2: a position: the projectile lands as nothing (a miss, a target gone, a source destroyed).
    /// </summary>
    public const string Position = "military.projectileEnd.position";
}

/// <summary>
/// What a projectile does where it lands, a kind of the military (docs/remake/mods.md §14.6): the end its target's
/// <see cref="ProjectileOwner.Kind"/> names. The flight is the base game's (<c>MilitaryProjectile::Update</c> S 00572fa0: at
/// its flight time the projectile lands, then it is deleted and its links go); the end decides what landing does and which link
/// at the target goes with the projectile. The base game's three are the original's kinds 0..2; a kind no end has lands as a
/// position, as the original's <c>else</c> branch does. A mod adds an end under a name of its own with an id of 3 or more and
/// shoots with it at a cell, a settler or a building (<see cref="ProjectileList.ShootAt(Village.Building, MapPos, int,
/// Sadk.Engine.Content.ProjectileType, string)"/> and its overloads): the projectile then holds its target's link, and a target
/// that goes before it lands leaves it the cell where it stood, the end kept. A class with a parameterless constructor under a
/// base name replaces that end (its id must stay the same). One object serves every match: an end keeps nothing of its own.
/// <code><![CDATA[
/// [SlotImplementation("firestorm.burn")]
/// public sealed class Burn : ProjectileEndKind
/// {
///     public override int Id => 3;
///     public override bool Land(MilitarySystem military, Projectile p) => Fires.Start(military.World, p.Target.Cell);
/// }
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
[Slot(ProjectileEndNames.Registry, Pieces = true)]
public interface IProjectileEnd
{
    /// <summary>
    /// The end's number, the target kind of the projectiles that land with it: the original's 0..2 for the base game's, 3 or more
    /// for a mod's. Unique in the mod set; saved with every projectile.
    /// </summary>
    int Id { get; }

    /// <summary>
    /// The entity the projectile flies at, as the presentation draws it (<see cref="ProjectileAdded"/>); none for a position.
    /// </summary>
    EntityId TargetOf(Projectile projectile);

    /// <summary>
    /// The projectile lands (its elapsed ticks reached its flight ticks): whether it hit something (<see cref="ProjectileEnded"/>).
    /// It runs inside the simulation's tick, in the projectiles' order.
    /// </summary>
    bool Land(MilitarySystem military, Projectile projectile);

    /// <summary>
    /// The projectile is deleted (<c>MilitaryProjectile::Destruct</c> S 00572ca0): its link at the target goes. The links at
    /// its source go by the base game's rule after this.
    /// </summary>
    void Unlink(MilitarySystem military, Projectile projectile);
}

/// <summary>
/// The base of a projectile end (<see cref="IProjectileEnd"/>): the target entity is the projectile's settler, else its building
/// (none for a cell); it lands as nothing; the target forgets it as it is deleted (<see cref="ProjectileList.UnlinkTarget"/>).
/// </summary>
[ModApi(Since = "0.4")]
public abstract class ProjectileEndKind : IProjectileEnd
{
    /// <inheritdoc/>
    public abstract int Id { get; }

    /// <inheritdoc/>
    public virtual EntityId TargetOf(Projectile projectile) =>
        projectile.Target.Settler.IsValid ? projectile.Target.Settler : projectile.Target.Building;

    /// <inheritdoc/>
    public virtual bool Land(MilitarySystem military, Projectile projectile) => false;

    /// <inheritdoc/>
    public virtual void Unlink(MilitarySystem military, Projectile projectile) => military.ProjectileList.UnlinkTarget(projectile);
}

#pragma warning disable CS1591 // each is the original's target kind of its number (ProjectileEndNames)
[ModApi(Since = "0.4"), SlotImplementation(ProjectileEndNames.Settler)]
public sealed class CoreGameSettlerEnd : ProjectileEndKind
{
    public override int Id => 0;
    public override EntityId TargetOf(Projectile projectile) => projectile.Target.Settler;
    public override bool Land(MilitarySystem military, Projectile projectile) => military.ProjectileList.LandOnSettler(projectile);
    public override void Unlink(MilitarySystem military, Projectile projectile) => military.ProjectileList.UnlinkTargetSettler(projectile);
}

[ModApi(Since = "0.4"), SlotImplementation(ProjectileEndNames.Building)]
public sealed class CoreGameBuildingEnd : ProjectileEndKind
{
    public override int Id => 1;
    public override EntityId TargetOf(Projectile projectile) => projectile.Target.Building;
    public override bool Land(MilitarySystem military, Projectile projectile) => military.ProjectileList.LandOnBuilding(projectile);
    public override void Unlink(MilitarySystem military, Projectile projectile) => military.ProjectileList.UnlinkTargetBuilding(projectile);
}

[ModApi(Since = "0.4"), SlotImplementation(ProjectileEndNames.Position)]
public sealed class CoreGamePositionEnd : ProjectileEndKind
{
    public override int Id => 2;
    public override EntityId TargetOf(Projectile projectile) => EntityId.None;
    public override void Unlink(MilitarySystem military, Projectile projectile) { }
}
#pragma warning restore CS1591

/// <summary>
/// The projectile ends of a match (<see cref="MilitarySystem.ProjectileEnds"/>), resolved once per world.
/// </summary>
public static class ProjectileEnds
{
    /// <summary>
    /// The base game's ends (<see cref="ProjectileEndNames"/>) are the original's three target kinds.
    /// </summary>
    public static int BaseCount => 3;

    /// <summary>
    /// Every end of <see cref="ProjectileEndNames.Registry"/>, in the order of their ids.
    /// </summary>
    /// <exception cref="InvalidOperationException">a base end is missing, two ends share an id, or a mod's id is below 3</exception>
    internal static IProjectileEnd[] Resolve(NamedImplementations named)
    {
        var ends = new List<(string Name, IProjectileEnd End)>();
        if (named.Registry(ProjectileEndNames.Registry) is { } registry)
            foreach (var e in registry.Entries)
                if (named.TryGet<IProjectileEnd>(ProjectileEndNames.Registry, e.Name, out var end)) ends.Add((e.Name, end));
        ends.Sort((a, b) => a.End.Id.CompareTo(b.End.Id));
        for (int i = 1; i < ends.Count; i++)
            if (ends[i].End.Id == ends[i - 1].End.Id)
                throw new InvalidOperationException($"the projectile ends {ends[i - 1].Name} and {ends[i].Name} share the id {ends[i].End.Id}");
        for (int id = 0; id < BaseCount; id++)
            if (id >= ends.Count || ends[id].End.Id != id)
                throw new InvalidOperationException($"the projectile end {id} of the base game is missing (a mod's end needs an id of {BaseCount} or more)");
        return ends.Select(e => e.End).ToArray();
    }
}
