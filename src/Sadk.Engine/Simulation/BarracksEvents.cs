namespace Sadk.Engine.Simulation;

/// <summary>
/// A part of a building's soldier training was switched (commands 0x20018 / 0x20019, <c>SoldierTraining::SetSlotEnabled</c>
/// S 00566db0, <c>SetUpgradeEnabled</c> S 00566dd0; military.md §3.4): the barracks panel reads the new switches from the
/// building's training.
/// </summary>
/// <param name="Id">The building.</param>
[ModApi]
public sealed record TrainingChanged(EntityId Id) : SimEvent;
