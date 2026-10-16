using Godot;
using Core.Game.Rendering.Objects;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.LivingMap;

/// <summary>
/// The growing and disappearing deposits of a running world on the map objects layer (rendering.md §3.12; sim-boundary.md
/// §6.2, state the scene samples per tick): a deposit shown with a growth below 1 or announced as disappearing is followed;
/// once per frame with new ticks its <see cref="IGrowthView"/> is read and its object's transform set from the one it was
/// placed with:
/// <list type="bullet">
/// <item><description>growth (<c>TreeInstance::UpdateAnimation</c> S 006dcb10, <c>WheatInstance::UpdateAnimation</c> S 006dc590):
/// the model axes scaled by <c>min(1, w·g)</c> across and <c>min(1, h·g)</c> up, with the factors of the element type in
/// <c>visuals/map-objects.xml</c> (<see cref="MapObjectVisuals.GrowthOf"/>);</description></item>
/// <item><description>removal (<c>MapObjLayer::AnimateMeshesAndLevelFades</c> S 0068d160): lowered by
/// <c>depletedTicks / 20</c> of its model's height, so it sinks into the ground over its last 20 updates.</description></item>
/// </list>
/// A deposit stops being followed when it is grown and not disappearing, or gone. The original fades each change over
/// 0.1 s; here the value steps once per tick [presentation only].
/// </summary>
public sealed class DepositGrowth
{
    readonly MapObjectVisuals visuals;
    readonly Dictionary<EntityId, Transform3D?> followed = new();
    readonly List<EntityId> done = new();

    public DepositGrowth(MapObjectVisuals visuals) => this.visuals = visuals;

    /// <summary>
    /// The deposits followed now.
    /// </summary>
    public int Count => followed.Count;

    /// <summary>
    /// One event of a published tick record, after the map objects took it (so a shown deposit's object exists).
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case DepositShown s:
                // shown again (sown anew): a new object with a new placement
                followed.Remove(s.Id);
                if (s.Growth < 1.0f) followed[s.Id] = null;
                break;
            case DepositDepleted d:
                followed.TryAdd(d.Id, null);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Deposit:
                followed.Remove(r.Id);
                break;
        }
    }

    /// <summary>
    /// Sets the followed deposits' objects from the world's state after a frame's ticks.
    /// </summary>
    public void Update(IWorldView world, ObjectLayer layer, MapData map)
    {
        if (followed.Count == 0) return;
        done.Clear();
        foreach (var (id, placed) in followed.ToArray())
        {
            var oid = new ObjectId(id.Value);
            if (layer.Get(oid) is not { } record || !world.TryGet<IGrowthView>(id, out var growth))
            {
                done.Add(id);
                continue;
            }
            var basis = placed ?? record.Transform;
            if (placed is null) followed[id] = basis;
            var t = basis;
            var type = map.Settings.Elements.TryGetValue(record.Element, out var element) ? element.Type : null;
            if (visuals.GrowthOf(type) is { } f && growth.Growth < 1.0f)
            {
                float g = Math.Max(0f, growth.Growth);
                float across = f.Width > 0 ? Math.Min(1f, f.Width * g) : 1f, up = f.Height > 0 ? Math.Min(1f, f.Height * g) : 1f;
                t = new Transform3D(basis.Basis * Basis.FromScale(new Vector3(across, up, across)), basis.Origin);
            }
            if (growth.DepletedTicks > 0 && record.Visual is { } v)
            {
                float sink = Math.Min(1f, growth.DepletedTicks / (float)ResourceSystem.RemovalTicks) * v.Bounds.Size.Y * basis.Basis.Scale.Y;
                t = new Transform3D(t.Basis, t.Origin - new Vector3(0, sink, 0));
            }
            layer.UpdateObject(oid, t);
            if (growth.Growth >= 1.0f && growth.DepletedTicks == 0) done.Add(id);
        }
        foreach (var id in done) followed.Remove(id);
    }
}
