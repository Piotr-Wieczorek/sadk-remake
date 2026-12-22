using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// The building layer's source in a match (docs/remake/renderer.md §13.1): the world's building events of the published
/// tick records, in order (<see cref="BuildingAdded"/>, <see cref="EntityRemoved"/> of a building,
/// <see cref="ConstructionChanged"/>, <see cref="BuildingCompleted"/>, <see cref="HitpointsChanged"/> (the fires), the ruins'
/// <see cref="RemainsAdded"/> and <see cref="EntityRemoved"/>, and an
/// upgrade's <see cref="UpgradeStarted"/>, <see cref="UpgradeChanged"/>, <see cref="UpgradeCancelled"/>, and the military flag
/// and a catapult's running shot from <see cref="BuildingRenderInputsChanged"/>), with the owners' colour indices from
/// <see cref="PlayerAdded"/>. It reads nothing of the world (docs/remake/sim-boundary.md §4.4). It keeps the buildings it has seen, so a layer that connects later gets them all. An upgrade's
/// completion is the building's removal (<see cref="BuildingExit.Vanish"/>) and its addition as the target type in the same
/// tick. It keeps each building's render inputs as the records last said them: the match's <see cref="IBuildingInputs"/>.
/// </summary>
public sealed class SimulationBuildings : IBuildingSource, IBuildingInputs
{
    readonly Dictionary<long, (BuildingSpawn Spawn, BuildingState State)> current = new();
    // the render inputs of the buildings known, from their first BuildingRenderInputsChanged (IBuildingInputs)
    readonly Dictionary<long, BuildingRenderInputs> inputs = new();
    // the ruins (from their RemainsAdded until their EntityRemoved)
    readonly Dictionary<long, RemainsSpawn> ruins = new();
    // the buildings whose type carries a military flag (BuildingFlags.HasFlag: a mod's provider or the original's rule)
    readonly Dictionary<long, Sadk.Engine.Content.BuildingDef> flagged = new();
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
    /// The world stands still (<see cref="FeedTarget.Standing"/>): no military flag and no catapult shot is shown.
    /// </summary>
    public bool Standing { get; set; }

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
                // a flagged type's flag before the building's first render inputs: the flag of a building that has none yet
                // (the bare pole of the original's rule); the inputs follow in the same record
                if (a.Type?.Definition is Sadk.Engine.Content.BuildingDef def && BuildingFlags.HasFlag(def) && !Standing)
                {
                    flagged[a.Id.Value] = def;
                    state = state with { Flag = BuildingFlags.FlagOf(def, BuildingRenderInputs.None) };
                }
                else flagged.Remove(a.Id.Value);
                var spawn = new BuildingSpawn(a.Id.Value, a.Type?.Key ?? "", a.Tribe?.Key ?? "", a.Owner, colour, new Cell(a.Cell.X, a.Cell.Y), state);
                if (!current.ContainsKey(a.Id.Value)) order.Add(a.Id.Value);
                current[a.Id.Value] = (spawn, state);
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
                inputs.Remove(r.Id.Value);
                flagged.Remove(r.Id.Value);
                catapults.Remove(r.Id.Value);
                sink?.Remove(r.Id.Value, r.LeavesRemains ? BuildingExit.Demolish : BuildingExit.Vanish);
                break;
            case ConstructionChanged c when current.TryGetValue(c.Id.Value, out var b):
            {
                var state = BuildingState.FromRemaining(c.RemainingA, c.RemainingB, b.State);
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
            case BuildingRenderInputsChanged i when current.TryGetValue(i.Building.Value, out var b):
            {
                inputs[i.Building.Value] = i.Inputs;
                if (Standing) break;
                // the military flag as the original's flag renderer reads the logic each frame (DrawFlags S 006d2820), and a
                // catapult's running shot (CatapultBuilding::Update S 006d6000 reads the logic catapult's fire stamp every
                // tick): both as the tick left them
                long id = i.Building.Value;
                var flag = flagged.TryGetValue(id, out var type) ? BuildingFlags.FlagOf(type, i.Inputs) : b.State.Flag;
                bool firing = catapults.Contains(id) ? i.Inputs.CatapultFiring : b.State.CatapultFiring;
                if (flag == b.State.Flag && firing == b.State.CatapultFiring) break;
                var state = b.State with { Flag = flag, CatapultFiring = firing };
                current[id] = (b.Spawn, state);
                sink?.Update(id, state);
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
    /// A known building's render inputs as the records last said them (the stream's start values,
    /// <see cref="BuildingRenderInputs.None"/>, before its first change); false for a building not known.
    /// </summary>
    public bool TryGet(EntityId entity, out BuildingRenderInputs values)
    {
        if (!current.ContainsKey(entity.Value))
        {
            values = BuildingRenderInputs.None;
            return false;
        }
        if (!inputs.TryGetValue(entity.Value, out values)) values = BuildingRenderInputs.None;
        return true;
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
