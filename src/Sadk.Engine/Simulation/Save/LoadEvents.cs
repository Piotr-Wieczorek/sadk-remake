namespace Sadk.Engine.Simulation;

/// <summary>
/// The re-announcement of a loaded save begins (docs/remake/sim-boundary.md §5.1, §5.2): inside the world's build, after the
/// map part was read and before the post-load phase; every entity of the save follows as <see cref="EntityAdded"/> with
/// <see cref="AddReason.Loaded"/> in the original's post-load order (save-format.md §3.6), then the map layers as
/// <see cref="MapChanged"/>, then <see cref="LoadRebuildEnd"/>. A world built from a map does not emit the pair.
/// </summary>
/// <param name="Tick">the tick the save was written after</param>
public sealed record LoadRebuildBegin(int Tick) : SimEvent;

/// <summary>
/// The re-announcement of a loaded save ended (<see cref="LoadRebuildBegin"/>); <see cref="WorldBuildEnd"/> follows.
/// </summary>
public sealed record LoadRebuildEnd : SimEvent;
