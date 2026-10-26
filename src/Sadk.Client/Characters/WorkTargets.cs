using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// What the figures face beyond the simulation's work view (<see cref="ISettlerWorkView"/>: the work, the site, the ship, the
/// rough path): the opponent a soldier fights.
/// </summary>
public static class WorkTargets
{
    /// <summary>
    /// The opponent a soldier fights (<c>Soldier +0x278</c>, the fight state's <c>+0x48</c>; <c>CharacterSoldier::Update</c>
    /// S 006c7f80 faces it while the reference is valid), at its movement's fine position (<c>+0x11c</c>,
    /// <c>FaceEntity</c> S 006c7b10); null for none.
    /// </summary>
    public static FinePos? OpponentOf(IWorldView world, long soldier) =>
        world.TryGet<ISoldierView>(new EntityId(soldier), out var s) && s.Opponent.IsValid
        && world.TryGet<IEntityView>(s.Opponent, out var opponent) ? opponent.FinePos : null;
}
