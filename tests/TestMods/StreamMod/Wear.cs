using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace StreamMod;

/// <summary>
/// What the main thread keeps of a building's wear (docs/remake/mod-api.md §5.3, the acceptance of a mod's stream): the read
/// model's generator writes the stream's members and its change event <c>WearShownChanged(EntityId Entity, WearShown
/// Values)</c>. A building without wear (the start, <c>default</c>) costs no event.
/// </summary>
[Stream("streammod.wear", Kind = "building")]
public readonly partial record struct WearShown(int Level, bool Worn);

/// <summary>
/// The component <c>streammod.wear</c> on a building.
/// </summary>
[SlotImplementation(Name)]
public sealed class WearType : IComponentType
{
    public const string Name = "streammod.wear";

    public IEnumerable<string> CheckParameters(SlotUse use, Registry registry) => Array.Empty<string>();

    public ComponentState Create(in ComponentContext component) => new Wear();
}

/// <summary>
/// A building's wear: one level per 20 ticks, five at most. Saved and hashed with the match by the component store.
/// </summary>
public sealed class Wear : SavedComponentState
{
    [Saved] public int Ticks { get; set; }

    public int Level => Math.Min(Ticks / 20, 5);

    public override void Tick(in ComponentContext component)
    {
        int before = Level;
        Ticks++;
        // where the values are made: the mark, so the announcer compares this building after the tick
        if (Level != before) component.World.Stream<WearShown>().Mark(component.Entity);
    }
}

/// <summary>
/// The stream's source: every 15 ticks the next building in id order gets the component, and the first fully worn one is
/// mended (its component goes, so its values go back to the start). It marks every change (<see cref="MarksChanges"/>).
/// </summary>
[SimSystem("streammod.wear")]
public sealed class WearSystem : SimSystem, IStreamSource<WearShown>
{
    readonly List<EntityId> buildings = new();
    readonly List<ComponentInstance> held = new();
    StreamAnnouncer<WearShown> stream = null!;

    public override void Start(MatchSetup setup) => stream = World.Stream<WearShown>();

    public override void Update()
    {
        if (World.Tick % 15 != 0 || ((IWorldView)World).Map is not { } map) return;
        buildings.Clear();
        World.Query(EntityKind.Building, new GridRect(0, 0, map.Width, map.Height), buildings);
        if (buildings.Count == 0) return;
        var worn = buildings[World.Tick / 15 % buildings.Count];
        if (World.Components.Attach(worn, WearType.Name) is not null) stream.Mark(worn);
        held.Clear();
        held.AddRange(World.Components.All(WearType.Name));
        foreach (var c in held)
        {
            if (c.State is not Wear { Level: 5 }) continue;
            World.Components.Detach(c.Holder.EntityId, WearType.Name);
            stream.Mark(c.Holder.EntityId);
            break;
        }
    }

    public bool MarksChanges => true;

    public bool TryValuesOf(EntityId building, out WearShown values)
    {
        if (World.Components.Get<Wear>(building, WearType.Name) is { } w)
        {
            values = new WearShown(w.Level, w.Level >= 3);
            return true;
        }
        values = default;
        return false;
    }

    public void ListStreamed(List<EntityId> into)
    {
        foreach (var c in World.Components.All(WearType.Name)) into.Add(c.Holder.EntityId);
    }
}
