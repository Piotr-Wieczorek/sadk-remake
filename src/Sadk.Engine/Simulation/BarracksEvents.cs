using Sadk.Engine.Registry;

namespace Sadk.Engine.Simulation;

/// <summary>
/// A part of a building's soldier training was switched (commands 0x20018 / 0x20019, <c>SoldierTraining::SetSlotEnabled</c>
/// S 00566db0, <c>SetUpgradeEnabled</c> S 00566dd0; military.md §3.4) or a slot was given another soldier good
/// (<c>SoldierTraining.SetSlotGood</c>): the barracks panel reads the new switches and goods from the building's training.
/// </summary>
/// <param name="Id">The building.</param>
[ModApi]
public sealed record TrainingChanged(EntityId Id) : SimEvent;

/// <summary>
/// A training slot of a building finished its cycle: one unit of its soldier good went into the building's output stock and
/// the owner's statistics counted it (<c>VillageSoldierTrainingSlot_Finish</c> S 00569d10, military.md §3.4). Sent for every
/// soldier a slot trains, whether anyone listens or not.
/// </summary>
/// <param name="Building">The building.</param>
/// <param name="Owner">The building's owner, whose statistics counted the soldier.</param>
/// <param name="Good">The soldier good trained.</param>
[ModApi]
public sealed record SoldierTrained(EntityId Building, int Owner, RegistryEntry Good) : SimEvent;

/// <summary>
/// A building's promotion made a soldier (<c>VillageSoldierUpgrade_Finish</c> S 00569970, military.md §3.4): the output stock
/// paid the made level's cost (<c>gp_addCost</c>; in the base data the soldier one level below and the coin) and holds the new
/// soldier, which the owner's statistics counted. Sent for every soldier a promotion makes, whether anyone listens or not.
/// </summary>
/// <param name="Building">The building.</param>
/// <param name="Owner">The building's owner, whose statistics counted the soldier.</param>
/// <param name="From">The soldier good the cost held, the soldier that rose: the cost's first good that is a soldier of the
/// owner's tribe. None when the cost held no soldier: a level-0 soldier made from a weapon and a drink (the original's search
/// starts at level 0, [original-bug] S 00569970).</param>
/// <param name="To">The soldier good made.</param>
[ModApi]
public sealed record SoldierPromoted(EntityId Building, int Owner, RegistryEntry? From, RegistryEntry To) : SimEvent;
