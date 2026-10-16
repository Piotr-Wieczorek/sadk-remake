using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A building went away (the original's village callback slot +0x0c, raised first in <c>Building::dtor</c> S 0055ce70): the
/// common part of <see cref="EntityRemoved"/>, whether it leaves remains (finished, a type with <c>remains</c>, removed with
/// spilling; <c>RemoveBuilding</c> S 00559db0), whether it was torn down without effects (<c>Building+0x100</c>
/// <c>destroyed</c>: an ownership change, the batch-editing mode) and the tribe whose variant it was.
/// </summary>
public sealed record BuildingRemoved(EntityId Id, RegistryEntry? Type, int Owner, MapPos Cell, FinePos FinePos, RemoveReason Reason,
    bool LeavesRemains, bool Destroyed, RegistryEntry? Tribe)
    : EntityRemoved(Id, EntityKind.Building, Type, Owner, Cell, FinePos, Reason, LeavesRemains);

/// <summary>
/// A building's production component changed: switched on or off (command 0x2000a, <c>Production::SetEnabled</c> S 00565ff0),
/// a cycle started (<c>StartProductionCycle</c> S 005657c0) or ended (<c>OnProductionFinished</c> S 00565f80).
/// </summary>
public sealed record ProductionChanged(EntityId Id, bool Enabled, bool Running) : SimEvent;

/// <summary>
/// One of a building's stocks changed (input, output, site stock); the view (<see cref="IBuildingView"/>) has the counts.
/// </summary>
public sealed record BuildingStockChanged(EntityId Id) : SimEvent;

/// <summary>
/// A good flag of a building was switched (command 0x2001e, <c>GoodFlags::Toggle</c> S 00557630).
/// </summary>
public sealed record GoodFlagChanged(EntityId Id, RegistryEntry Good, bool Enabled) : SimEvent;

/// <summary>
/// A building's hit points changed (<c>Hitpoints::OnChanged</c> S 0055b8b0): regeneration, damage, an upgrade's rescale.
/// </summary>
public sealed record HitpointsChanged(EntityId Id, int Hitpoints, float Ratio) : SimEvent;

/// <summary>
/// A player message (sim-boundary.md §5.1, players group; the original's <c>PlayerMessages::Post</c> and its "post or
/// refresh" variant): the text key (<c>!Building constructed</c>), the category (the original's message type: 1 military,
/// 3 economy, 7 construction, ...), the arguments (a building's type name) and the cell it points at, or
/// <see cref="MapPos.None"/>. <c>Refresh</c>: the original replaces a message of the same key at the same place instead of
/// adding one.
/// </summary>
public sealed record MessagePosted(int Player, string Key, int Category, IReadOnlyList<string> Args, MapPos Cell, bool Refresh = false) : SimEvent;
