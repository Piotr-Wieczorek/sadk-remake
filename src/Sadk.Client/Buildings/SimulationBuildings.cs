using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The building layer's source in a match (docs/remake/renderer.md §13.1): the world's building events of the published
/// tick records, in order (<see cref="BuildingAdded"/>, <see cref="EntityRemoved"/> of a building,
/// <see cref="ConstructionChanged"/>, <see cref="BuildingCompleted"/>, <see cref="HitpointsChanged"/> (the fires), the ruins'
/// <see cref="RemainsAdded"/> and <see cref="EntityRemoved"/>, and an
/// upgrade's <see cref="UpgradeStarted"/>, <see cref="UpgradeChanged"/>, <see cref="UpgradeCancelled"/>), with the owners'
/// colour indices from
/// <see cref="PlayerAdded"/>. It keeps the buildings it has seen, so a layer that connects later gets them all. An upgrade's
/// completion is the building's removal (<see cref="BuildingExit.Vanish"/>) and its addition as the target type in the same
/// tick.
/// </summary>
public sealed class SimulationBuildings : IBuildingSource
{
    readonly Dictionary<long, (BuildingSpawn Spawn, BuildingState State)> current = new();
    // the ruins (from their RemainsAdded until their EntityRemoved)
    readonly Dictionary<long, RemainsSpawn> ruins = new();
    readonly HashSet<long> flagged = new();
    // the catapults (bp_setCatapult: the renderer makes them CatapultBuildings, BuildingRenderer::AddBuilding S 006a2bf0)
    readonly HashSet<long> catapults = new();
    readonly List<long> order = new();
    readonly int[] colourIndex = Enumerable.Range(0, 8).ToArray();
    readonly Func<int, Color> palette;
    IBuildingSink? sink;

    /// <param name="palette">the player colour of a colour index (the original's <c>g_PlayerColors</c> after <c>menu.cfg</c>)</param>
    public SimulationBuildings(Func<int, Color> palette) => this.palette = palette;

    /// <summary>
    /// The buildings known now.
    /// </summary>
    public int Count => current.Count;

    /// <summary>
    /// Applies one event of a published tick record; other events are left alone.
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case PlayerAdded p when p.Index is >= 0 and < 8:
                colourIndex[p.Index] = p.Colour;
                break;
            case BuildingAdded a:
            {
                var colour = a.Owner is >= 0 and < 8 ? palette(colourIndex[a.Owner]) : Colors.White;
                var state = BuildingState.FromRemaining(a.RemainingA, a.RemainingB);
                var spawn = new BuildingSpawn(a.Id.Value, a.Type?.Key ?? "", a.Tribe?.Key ?? "", a.Owner, colour, new Cell(a.Cell.X, a.Cell.Y), state);
                if (!current.ContainsKey(a.Id.Value)) order.Add(a.Id.Value);
                current[a.Id.Value] = (spawn, state);
                if (a.Type?.Definition is Sadk.Engine.Content.BuildingDef def && BuildingFlags.HasFlag(def)) flagged.Add(a.Id.Value);
                else flagged.Remove(a.Id.Value);
                if (a.Type?.Definition is Sadk.Engine.Content.BuildingDef { Military.Catapult: true }) catapults.Add(a.Id.Value);
                else catapults.Remove(a.Id.Value);
                sink?.Add(spawn);
                break;
            }
            case RemainsAdded a:
            {
                // Scene::OnRemainsAdded S 0067f210 → BuildingRenderer::AddRuin S 006a19b0
                var spawn = new RemainsSpawn(a.Id.Value, a.Type?.Key ?? "", a.Tribe?.Key ?? "", new Cell(a.Cell.X, a.Cell.Y),
                    Building: a.BuildingType?.Key);
                ruins.Remove(a.Id.Value);
                ruins[a.Id.Value] = spawn;
                sink?.AddRemains(spawn);
                break;
            }
            case EntityRemoved r when r.Kind == EntityKind.Remains:
                // the ruin goes with its remains object (BuildingRenderer::RemoveInstance S 0069fa20)
                if (ruins.Remove(r.Id.Value)) sink?.Remove(r.Id.Value, BuildingExit.Vanish);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building:
                if (current.Remove(r.Id.Value)) order.Remove(r.Id.Value);
                flagged.Remove(r.Id.Value);
                catapults.Remove(r.Id.Value);
                sink?.Remove(r.Id.Value, r.LeavesRemains ? BuildingExit.Demolish : BuildingExit.Vanish);
                break;
            case ConstructionChanged c when current.TryGetValue(c.Id.Value, out var b):
            {
                var state = BuildingState.FromRemaining(c.RemainingA, c.RemainingB) with
                {
                    Health = b.State.Health, Flag = b.State.Flag, CatapultFiring = b.State.CatapultFiring,
                };
                current[c.Id.Value] = (b.Spawn, state);
                sink?.Update(c.Id.Value, state);
                break;
            }
            case BuildingCompleted c when current.TryGetValue(c.Id.Value, out var b):
            {
                // an upgrade's construction completes the same way: the building keeps the upgrade until its type changes
                var state = b.State.Upgrade is null
                    ? BuildingState.Finished with { Health = b.State.Health, Flag = b.State.Flag, CatapultFiring = b.State.CatapultFiring }
                    : b.State with { Frame = 1, Build = 1 };
                current[c.Id.Value] = (b.Spawn, state);
                sink?.Update(c.Id.Value, state);
                break;
            }
            case HitpointsChanged h when current.TryGetValue(h.Id.Value, out var b) && b.State.Health != h.Ratio:
            {
                // Hitpoints::GetRatio: the fires burn by it (Building::UpdateFireEffects S 006abbb0); an unchanged ratio
                // (an upgrade's rescale) changes nothing drawn
                var state = b.State with { Health = h.Ratio };
                current[h.Id.Value] = (b.Spawn, state);
                sink?.Update(h.Id.Value, state);
                break;
            }
            case UpgradeStarted u when current.TryGetValue(u.Id.Value, out var b):
                SetUpgrade(u.Id.Value, b, new BuildingUpgrade(u.Target?.Key ?? "", 0, 0));
                break;
            case UpgradeChanged u when current.TryGetValue(u.Id.Value, out var b) && b.State.Upgrade is { } up:
                SetUpgrade(u.Id.Value, b, up with { Frame = 1 - Math.Clamp(u.RemainingB, 0, 1), Build = 1 - Math.Clamp(u.RemainingA, 0, 1) });
                break;
            case UpgradeCancelled u when current.TryGetValue(u.Id.Value, out var b):
                SetUpgrade(u.Id.Value, b, null);
                break;
        }
    }

    /// <summary>
    /// After a frame's ticks: the military flags of the buildings that have one (<see cref="BuildingFlags.HasFlag"/>: a mod's provider or the original's rule), read
    /// from the world's views as the original's flag renderer reads the logic each frame (<c>DrawFlags</c> S 006d2820), and the
    /// catapults' running shots (<see cref="BuildingState.CatapultFiring"/>); a changed state goes to the layer.
    /// </summary>
    public void Sample(IWorldView world)
    {
        foreach (long id in flagged)
        {
            if (!current.TryGetValue(id, out var b)) continue;
            var flag = BuildingFlags.FlagOf(world, new EntityId(id));
            if (flag == b.State.Flag) continue;
            var state = b.State with { Flag = flag };
            current[id] = (b.Spawn, state);
            sink?.Update(id, state);
        }
        // the catapults' shots: CatapultBuilding::Update S 006d6000 reads the logic catapult's fire stamp every tick
        // [inferred: sampled once per frame after its ticks; a shot lasts the shoot movie's ticks, so none is missed]
        foreach (long id in catapults)
        {
            if (!current.TryGetValue(id, out var b)) continue;
            bool firing = world.TryGet<IMilitaryBuildingView>(new EntityId(id), out var m) && m.CatapultFireStamp > 0f;
            if (firing == b.State.CatapultFiring) continue;
            var state = b.State with { CatapultFiring = firing };
            current[id] = (b.Spawn, state);
            sink?.Update(id, state);
        }
    }

    /// <summary>
    /// The state the layer was last given for a building, null for one not known.
    /// </summary>
    public BuildingState? StateOf(long id) => current.TryGetValue(id, out var b) ? b.State : null;

    void SetUpgrade(long id, (BuildingSpawn Spawn, BuildingState State) b, BuildingUpgrade? upgrade)
    {
        var state = b.State with { Upgrade = upgrade };
        current[id] = (b.Spawn, state);
        sink?.Update(id, state);
    }

    public IDisposable Connect(IBuildingSink sink)
    {
        foreach (var id in order)
        {
            var (spawn, state) = current[id];
            sink.Add(spawn with { State = state });
        }
        foreach (var ruin in ruins.Values) sink.AddRemains(ruin);
        this.sink = sink;
        return new Connection(this, sink);
    }

    sealed class Connection : IDisposable
    {
        readonly SimulationBuildings owner;
        readonly IBuildingSink sink;

        public Connection(SimulationBuildings owner, IBuildingSink sink)
        {
            this.owner = owner;
            this.sink = sink;
        }

        public void Dispose()
        {
            if (owner.sink == sink) owner.sink = null;
        }
    }
}
