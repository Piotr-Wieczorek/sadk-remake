using Core.Game.Navy;
using Core.Game.Rendering.FogOfWar;
using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Objects;

/// <summary>
/// The sea route buoys' fire (<c>S2CG::RouteBuoy</c>: <c>Tick</c> S 006dbd10, <c>StartFireEffect</c> S 006dbc30,
/// <c>UpdateAnimation</c> S 006dba70; sadk-resurrected <c>docs/sim/particles.md</c>, "Sea route buoys"). Every buoy of a
/// route (the first path cell's, and the last's when both ends are linked, <see cref="SimulationObjects"/>) burns
/// <see cref="Effect"/> while one of the ships assigned to the route (<see cref="IShipRouteView.Ships"/>, the original's
/// references at route +0x58) is a live ship, and stops at once (<c>Particles::Stop(true)</c>) when none is. The original
/// tests it on every logic tick for every buoy; the simulation announces when it changes
/// (<see cref="ShipRouteServedChanged"/>, docs/remake/sim-boundary.md §4.4), also for a loaded save's routes with the build's
/// record, and the fires follow what the records said last (<see cref="Update"/>, once per frame with records); nothing here
/// reads the world. A burning emitter is started once and kept (<c>StartByName</c> while none is attached),
/// looping, at the buoy-space point (0, <see cref="Height"/>, 0) moved with the buoy's bob every frame.
/// <para>
/// Hidden: the original freezes the emitter of a buoy whose terrain block is not both in view and revealed
/// (<c>SetVisible(!hidden)</c>, <c>TerrainCell::SetVisible</c> S 006b4f80); the remake stops it while the fog of war does
/// not show the buoy's block and starts it again when it does (out of view Godot does not draw it), which looks the same
/// but for the fire's start.
/// </para>
/// </summary>
public sealed class RouteBuoyFires(IParticles? particles, ObjectLayer objects, MapGeometry geometry, IFogOfWar? fog)
{
    /// <summary>
    /// The effect, the original's literal (<c>StartFireEffect</c> S 006dbc30, an executable constant).
    /// </summary>
    public const string Effect = "Buoy_Fire";

    /// <summary>
    /// The emitter's height in the buoy's space (<c>UpdateAnimation</c> S 006dba70, an executable constant).
    /// </summary>
    public const float Height = 3.75f;

    // each route's buoys: their cells and fires (one or two)
    readonly Dictionary<EntityId, (MapPos[] Cells, IEffectHandle?[] Fires)> routes = new();
    // the routes the records last said are served (ShipRouteServedChanged)
    readonly HashSet<EntityId> served = new();

    /// <summary>
    /// The routes shown: a route's buoys come with its <see cref="ShipRouteAdded"/> and go with its removal.
    /// </summary>
    public void Apply(SimEvent e)
    {
        if (e is ShipRouteAdded r)
        {
            Forget(r.Id);
            if (r.Path.Count == 0) return;
            MapPos[] cells = r.Linked ? [r.Path[0], r.Path[^1]] : [r.Path[0]];
            routes[r.Id] = (cells, new IEffectHandle?[cells.Length]);
        }
        else if (e is ShipRouteServedChanged s)
        {
            if (s.Served) served.Add(s.Route);
            else served.Remove(s.Route);
        }
        else if (e is EntityRemoved removed) Forget(removed.Id);
    }

    /// <summary>
    /// Whether the records last said a route is served (its buoys burn where they are shown).
    /// </summary>
    public bool Burns(EntityId route) => served.Contains(route);

    /// <summary>
    /// Every buoy's fire after what the records said last (<c>RouteBuoy::Tick</c> S 006dbd10), and after what the fog of war
    /// shows now.
    /// </summary>
    public void Update()
    {
        if (particles is null) return;
        foreach (var (id, (cells, fires)) in routes)
        {
            bool burns = served.Contains(id);
            for (int end = 0; end < fires.Length; end++)
            {
                bool shown = fog is null || fog.ShowsBlockOf(cells[end].X, cells[end].Y);
                var fire = fires[end];
                if (burns && shown)
                {
                    if (fire is { Alive: true, Emits: true } || objects.Get(new ObjectId(id.Value, end)) is not { } buoy) continue;
                    var at = buoy.Transform;
                    float water = geometry.WaterY;
                    fire = fires[end] = particles.Start(Effect, null, EmitterAt(at, water, 0));
                    particles.Follow(fire, t => EmitterAt(at, water, t));
                }
                else if (fire is not null)
                {
                    particles.Stop(fire, immediate: true);
                    fires[end] = null;
                }
            }
        }
    }

    /// <summary>
    /// The emitter's place at a time: the buoy-space point (0, <see cref="Height"/>, 0) of the buoy as it bobs, the
    /// buoy's vertex shader's rule (<c>routebuoy.gdshaderinc</c>, <c>UpdateAnimation</c> S 006dba70): its height the water
    /// level + 0.15 sin(0.45π t + x + 143.5 z) in the original's axes (z negated), t the renderer's game time as the shader
    /// takes it (<c>sadk_time</c>, modulo 3600).
    /// </summary>
    public static Vector3 EmitterAt(Transform3D buoy, float waterY, double time)
    {
        var o = buoy.Origin;
        float t = (float)(time % 3600);
        float bob = 0.15f * MathF.Sin(t * MathF.PI * 0.45f + o.X + -o.Z * 143.5f);
        var p = buoy * new Vector3(0, Height, 0);
        return p with { Y = p.Y - o.Y + waterY + bob };
    }

    void Forget(EntityId id)
    {
        served.Remove(id);
        if (!routes.Remove(id, out var r)) return;
        foreach (var f in r.Fires)
            if (f is not null) particles?.Stop(f, immediate: true);
    }
}
