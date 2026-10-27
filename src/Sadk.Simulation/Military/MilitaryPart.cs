using Core.Game.Map;
using Core.Game.Settlers;
using Core.Game.Village;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;

namespace Core.Game.Military;

/// <summary>
/// A part of the field military that <see cref="MilitarySystem"/> owns (its fights, assignment pass, cell searches, strikes,
/// projectiles, catapults, garrisons, distances, allocation, attacks and soldier jobs). The system keeps the tick order, the
/// save sections and the seams; a part reaches the world and the seams through it, and its sibling parts through the
/// properties it declares.
/// </summary>
public abstract class MilitaryPart
{
    private protected MilitaryPart(MilitarySystem military) => Military = military;

    /// <summary>
    /// The system that owns the part.
    /// </summary>
    protected MilitarySystem Military { get; }

    private protected World World => Military.World;

    private protected MapSystem Map => Military.Map;

    private protected VillageSystem Village => Military.Village;

    private protected PlayerTable Players => Military.Players;

    private protected MilitaryConfigDef Config => Military.Config;

    private protected GameConfigDef GameConfig => Military.GameConfig;

    private protected IMilitarySacrifices? Sacrifices => Military.Sacrifices;

    private protected IMilitaryNavy? Navy => Military.Navy;

    private protected IMilitaryAi? Ai => Military.Ai;

    private protected bool CinematicActive => Military.CinematicActive;

    private protected bool IsPeaceTime(int player) => Military.IsPeaceTime(player);

    private protected Soldier? SoldierById(EntityId id) => Military.SoldierById(id);

    private protected Building? BuildingById(EntityId id) => Military.BuildingById(id);
}
