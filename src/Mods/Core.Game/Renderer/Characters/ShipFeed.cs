using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// What a presentation adapter feeds into the character layer (<see cref="CharacterLayer"/> implements it; a test records it).
/// </summary>
public interface ICharacterTarget
{
    /// <summary>
    /// <see cref="CharacterLayer.Add"/>.
    /// </summary>
    bool Add(long id, CharacterSpec spec, int tick, CharacterPose pose);

    /// <summary>
    /// <see cref="CharacterLayer.Sample"/>.
    /// </summary>
    bool Sample(long id, int tick, CharacterPose pose);

    /// <summary>
    /// <see cref="CharacterLayer.Play"/>.
    /// </summary>
    bool Play(long id, ClipRequest clip);

    /// <summary>
    /// <see cref="CharacterLayer.SetInstanceValue"/>.
    /// </summary>
    bool SetInstanceValue(long id, float value);

    /// <summary>
    /// <see cref="CharacterLayer.Remove"/>.
    /// </summary>
    bool Remove(long id);
}

/// <summary>
/// The presentation adapter from the simulation's ships to the character layer (docs/remake/sim-boundary.md §4.2 step 3, §5,
/// §6.2; the original's <c>S2CG::Ship</c>, animation-models.md §3.17): each published tick record in order, its events first,
/// then its motion samples.
/// <list type="bullet">
/// <item><c>EntityAdded</c> of a ship → <see cref="ICharacterTarget.Add"/> in the family <see cref="CharacterFamily.Ship"/>
/// with the owner's tribe name (<c>tp_setName</c>, the <c>tribe</c> of <c>ships.xml &lt;Ship&gt;</c>), colour and tribe from
/// <c>PlayerAdded</c>, on its cell's vertex at the water level;</item>
/// <item>a motion sample → <see cref="ICharacterTarget.Sample"/>: the point between the step's two vertices at the progress,
/// at the water level (<c>Ship::UpdateVisuals</c> S 006a5cc0 puts the ship on <c>TerrainGrid::GetSeaLevelHeight</c>
/// S 00687050), turned toward the step plus a quarter turn (the yaw of <c>UpdateVisuals</c> is the hex direction's yaw
/// + π/2, S 006a5e12);</item>
/// <item>the clip (<c>Ship::Update</c> S 006a54c0): <c>move</c> while under way, else <c>sink</c> (once, held) in the ship
/// states 6 and 7, else <c>idle</c>; a change of clip starts the new one at the tick;</item>
/// <item>the swell (<c>UpdateVisuals</c>): the instance value 0 for a ship still on the slipway (no swell), 1 at rest,
/// 2 under way, read by <c>characters/ship.gdshader</c>;</item>
/// <item><c>EntityRemoved</c> of a ship → <see cref="ICharacterTarget.Remove"/>.</item>
/// </list>
/// The ship's state and construction come from its view (<see cref="IShipView"/>) when the world is given. The simulation
/// never waits for the presentation; nothing here goes back.
/// </summary>
public sealed class ShipFeed
{
    /// <summary>
    /// The quarter turn <c>Ship::UpdateVisuals</c> adds to the hex direction's yaw (S 006a5e12: the float at S 007fccfc over
    /// 180 times π / 2, 1.5707964).
    /// </summary>
    public const float YawOffset = MathF.PI / 2;

    sealed class Hull
    {
        public CharacterPose Pose;
        public string Clip = "";
        public float Swell = -1;
        public bool Moving;
    }

    readonly ICharacterTarget layer;
    readonly Func<FinePos, Vector3> vertex;
    readonly float waterY;
    readonly Dictionary<int, (int Colour, RegistryEntry? Tribe)> players = new();
    readonly Dictionary<long, Hull> hulls = new();

    /// <summary>
    /// A feed into <paramref name="layer"/> that places the ships with the map's vertices at its water plane.
    /// </summary>
    public ShipFeed(ICharacterTarget layer, MapGeometry geometry) : this(layer, p => geometry.Vertex(p.X, p.Y), geometry.WaterY) { }

    /// <summary>
    /// A feed with the vertex positions and the water height given.
    /// </summary>
    public ShipFeed(ICharacterTarget layer, Func<FinePos, Vector3> vertex, float waterY)
    {
        this.layer = layer;
        this.vertex = vertex;
        this.waterY = waterY;
    }

    /// <summary>
    /// The ships the feed knows.
    /// </summary>
    public int Count => hulls.Count;

    /// <summary>
    /// The clip a ship plays now (empty for an unknown ship).
    /// </summary>
    public string ClipOf(long id) => hulls.TryGetValue(id, out var h) ? h.Clip : "";

    /// <summary>
    /// The swell value a ship has now (−1 for an unknown ship).
    /// </summary>
    public float SwellOf(long id) => hulls.TryGetValue(id, out var h) ? h.Swell : -1;

    /// <summary>
    /// One published record: its events, then its motion samples; the ships' clips and swell from their views when
    /// <paramref name="world"/> is given.
    /// </summary>
    public void Apply(TickRecord record, IWorldView? world = null)
    {
        int tick = record.Tick;
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case PlayerAdded p:
                    players[p.Index] = (p.Colour, p.Tribe);
                    break;
                case EntityAdded a when a.Kind == EntityKind.Ship:
                    Add(a, tick, world);
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Ship:
                    if (hulls.Remove(r.Id.Value)) layer.Remove(r.Id.Value);
                    break;
            }
        foreach (var m in record.Motion.Span)
        {
            if (!hulls.TryGetValue(m.Id.Value, out var h)) continue;
            var from = Water(m.From);
            var to = Water(m.To);
            float heading = m.From != m.To ? CharacterPose.HeadingTowards(from, to) + YawOffset : h.Pose.Heading;
            h.Pose = new CharacterPose(from.Lerp(to, Mathf.Clamp(m.Progress, 0f, 1f)), heading);
            h.Moving = m.Moving;
            layer.Sample(m.Id.Value, tick, h.Pose);
        }
        foreach (var (id, h) in hulls) Animate(id, h, tick, world);
    }

    void Add(EntityAdded a, int tick, IWorldView? world)
    {
        var (colour, tribe) = players.GetValueOrDefault(a.Owner, (-1, null));
        string type = (tribe?.Definition as TribeDef)?.Name ?? "";
        var h = new Hull { Pose = new CharacterPose(Water(a.FinePos), YawOffset) };
        if (!layer.Add(a.Id.Value, new CharacterSpec(CharacterFamily.Ship, type, colour, tribe?.OriginalId), tick, h.Pose)) return;
        hulls[a.Id.Value] = h;
        Animate(a.Id.Value, h, tick, world);
    }

    // Ship::Update S 006a54c0: under way → move (state 1), else sink (2, played once and held) in the ship states 6 and 7, else
    // idle (0); UpdateVisuals S 006a5cc0: no swell while the ship is unfinished (its bRenderable, +0xd4)
    void Animate(long id, Hull h, int tick, IWorldView? world)
    {
        IShipView? view = null;
        if (world is not null && world.TryGet<IShipView>(new EntityId(id), out var v)) view = v;
        string clip = h.Moving ? "move" : view?.State is 6 or 7 ? "sink" : "idle";
        if (clip != h.Clip)
        {
            h.Clip = clip;
            layer.Play(id, new ClipRequest(clip, tick, clip == "sink"));
        }
        float swell = view is { Finished: false } ? 0 : h.Moving ? 2 : 1;
        if (swell != h.Swell)
        {
            h.Swell = swell;
            layer.SetInstanceValue(id, swell);
        }
    }

    Vector3 Water(FinePos p) => vertex(p) with { Y = waterY };
}
