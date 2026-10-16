using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The presentation adapter from the simulation's settlers to the character layer (docs/remake/sim-boundary.md §4.2 step 3,
/// §5, §6.2): each published tick record in order, its events first, then its motion samples.
/// <list type="bullet">
/// <item><c>EntityAdded</c> of a settler → <see cref="CharacterLayer.Add"/> with the settler definition named
/// <c>&lt;tribe name&gt;_&lt;profession name&gt;</c> (animation-models.md §6.1: the tribe's <c>tp_setName</c>, the good's
/// <c>gp_setName</c>), the owner's colour and tribe from <c>PlayerAdded</c>, its first pose at its vertex;</item>
/// <item>a motion sample → <see cref="CharacterLayer.Sample"/>: the point between the step's two vertices at the progress,
/// turned toward the step;</item>
/// <item><c>ActionTimerStarted</c> → the action's slot type until the timer runs out (a timer of <c>t</c> ticks started in tick
/// <c>N</c> runs out in tick <c>N + ceil(t)</c>, settlers-jobs.md §2.5), otherwise stand or walk
/// (<see cref="AnimationChoice"/>), played through <see cref="CharacterLayer.PlayType"/> when the type changes;</item>
/// <item><c>EntityRemoved</c> of a settler → <see cref="CharacterLayer.Remove"/>;</item>
/// <item>the poses pass through <see cref="Evasion"/> (the street evasion, <see cref="CharacterEvasion"/>), with
/// <c>SettlerPathChanged</c> (a figure's street) and <c>EntityRemoved</c> of a street; it runs at the end of each record.</item>
/// </list>
/// The simulation never waits for an animation; nothing here goes back.
/// </summary>
public sealed class SettlerFeed(CharacterLayer layer, MapGeometry geometry)
{
    sealed class Figure
    {
        public CharacterPose Pose;
        public int Type = -1;
        public int ActionKind;
        public int ActionEnd;
        public bool Moving;
        public string? Item;
        // a stack direction handed by the goods layer, not used yet (CCharacter +0x98 with +0x94 set)
        public float? Facing;
    }

    readonly Dictionary<int, (int Colour, RegistryEntry? Tribe)> players = new();
    readonly Dictionary<long, Figure> figures = new();

    /// <summary>
    /// The street evasion of the figures (the poses go to the layer through it).
    /// </summary>
    public CharacterEvasion Evasion { get; } = new(layer);

    /// <summary>
    /// The settlers the feed knows.
    /// </summary>
    public int Count => figures.Count;

    /// <summary>
    /// One published record: its events, then its motion samples, then the actions that ran out.
    /// </summary>
    public void Apply(TickRecord record)
    {
        int tick = record.Tick;
        foreach (var e in record.Events.Span)
            switch (e)
            {
                case PlayerAdded p:
                    players[p.Index] = (p.Colour, p.Tribe);
                    break;
                case EntityAdded a when a.Kind == EntityKind.Settler:
                    Add(a, tick);
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Settler:
                    Evasion.Remove(r.Id.Value);
                    if (figures.Remove(r.Id.Value)) layer.Remove(r.Id.Value);
                    break;
                case EntityRemoved r when r.Kind == EntityKind.Street:
                    Evasion.StreetRemoved(r.Id.Value);
                    break;
                case SettlerPathChanged pc:
                    Evasion.PathChanged(pc.Id.Value);
                    break;
                case ActionTimerStarted t when figures.TryGetValue(t.Entity.Value, out var f):
                    f.ActionKind = t.Kind;
                    f.ActionEnd = tick + (int)MathF.Ceiling(t.TotalTicks);
                    Animate(t.Entity.Value, f, tick);
                    break;
            }
        foreach (var m in record.Motion.Span)
        {
            if (!figures.TryGetValue(m.Id.Value, out var f)) continue;
            var from = Vertex(m.From);
            var to = Vertex(m.To);
            float heading = m.From != m.To ? CharacterPose.HeadingTowards(from, to) : f.Pose.Heading;
            f.Pose = new CharacterPose(from.Lerp(to, Mathf.Clamp(m.Progress, 0f, 1f)), heading);
            f.Moving = m.Moving;
            Evasion.Motion(m.Id.Value, m);
            Evasion.Sample(m.Id.Value, tick, f.Pose);
            Animate(m.Id.Value, f, tick);
        }
        foreach (var (id, f) in figures)
            if (f.ActionKind != 0 && tick >= f.ActionEnd)
            {
                f.ActionKind = 0;
                Animate(id, f, tick);
            }
        Evasion.Tick(tick);
    }

    void Add(EntityAdded a, int tick)
    {
        var (colour, tribe) = players.GetValueOrDefault(a.Owner, (-1, null));
        var f = new Figure { Pose = new CharacterPose(Vertex(a.FinePos), 0f) };
        if (!layer.Add(a.Id.Value, SpecOf(a.Type?.Definition as GoodDef, tribe, colour), tick, f.Pose)) return;
        figures[a.Id.Value] = f;
        Evasion.Add(a.Id.Value, f.Pose);
        Animate(a.Id.Value, f, tick);
    }

    /// <summary>
    /// What a settler is drawn as (<c>CCharacterMgr::CreateCharacter</c> S 00695490): a carrier whose settler good carries the
    /// rule <see cref="Logic.GoodRulesDef.DrawnAsDonkey"/> (<c>good_oxen</c>, the Bavarians' second carrier of an upgraded
    /// street) is the pack animal of the <see cref="CharacterFamily.Ox"/> family (<c>CreateDonkeyCharacter</c> S 00694a70: no
    /// palette, the <c>&lt;Donkey&gt;</c>'s animations, its goods at the <c>&lt;Donkey link&gt;</c> bone, the same carrier
    /// render logic); every other settler is the settler definition named <c>&lt;tribe name&gt;_&lt;good name&gt;</c>
    /// (animation-models.md §6.1: the tribe's <c>tp_setName</c>, the good's <c>gp_setName</c>).
    /// </summary>
    public static CharacterSpec SpecOf(GoodDef? good, RegistryEntry? tribe, int colour)
    {
        if (good is { SettlerType: SettlerType.Carrier } && Logic.GoodRulesDef.Of(good) is { DrawnAsDonkey: true })
            return new CharacterSpec(CharacterFamily.Ox, "", colour, tribe?.OriginalId);
        return new CharacterSpec(CharacterFamily.Settler, $"{(tribe?.Definition as TribeDef)?.Name ?? ""}_{good?.Name ?? ""}", colour,
            tribe?.OriginalId);
    }

    /// <summary>
    /// The good of the item in a settler's hands changed (the selection key A of <c>SetSelectionKeys</c> S 006c60a0, set by
    /// <c>SetOverrideItem</c> S 006c7460 when the goods layer attaches an item; animation-models.md §3.9): the name of the good
    /// (<c>gp_setName</c>), null for empty hands. A change of key forces the animation choice again, so a carrier walks with
    /// <c>WalkPlank</c> while he holds a plank. The original applies it at the character's next logic update, a tick later
    /// (<c>Scene::SyncLogicTick</c> S 00680550 updates the characters before the item attachments); here it applies at once.
    /// </summary>
    public void Hold(long id, string? good, int tick)
    {
        if (!figures.TryGetValue(id, out var f) || f.Item == good) return;
        f.Item = good;
        f.Type = -1;
        Animate(id, f, tick);
    }

    /// <summary>
    /// The goods layer handed the settler a stack's direction (<see cref="Goods.ItemLayer.DirectionHanded"/>: <c>CCharacter +0x98</c>
    /// with the flag <c>+0x94</c>, written by <c>Item::OnAddedToPile</c> S 006d0bd0, <c>OnRemovedFromPile</c> S 006d0c20 and
    /// <c>UpdateCarrierAttachment</c> S 006d09b0), the original's yaw in radians. It is kept, a later one replacing it, until the
    /// settler plays slot type 7 or 8 (the put-down and pick-up clips): <c>CCharacter::UpdateLogic</c> S 006909f0 then clears the
    /// flag and copies the direction into its movement's yaw (<c>CharacterMovement +0xe8</c>, the angle its matrix is turned by
    /// [inferred: the reader of +0xe8 was not followed]), so the carrier faces the stack he puts the good on or takes it from.
    /// A settler already playing one of the two turns at once.
    /// </summary>
    public void Face(long id, float heading, int tick)
    {
        if (!figures.TryGetValue(id, out var f)) return;
        f.Facing = heading;
        if (f.Type is 7 or 8) Turn(id, f, tick);
    }

    // the handed direction becomes the heading (the turn spans the tick, as every sample's)
    void Turn(long id, Figure f, int tick)
    {
        if (f.Facing is not { } heading) return;
        f.Facing = null;
        f.Pose = f.Pose with { Heading = heading };
        Evasion.Sample(id, tick, f.Pose);
    }

    // the slot type of the action, else stand or walk; a change starts the type's clip
    void Animate(long id, Figure f, int tick)
    {
        int type = f.ActionKind != 0 ? AnimationChoice.TypeOfActionTimer(f.ActionKind) : -1;
        if (type < 0) type = AnimationChoice.MovementType(f.Moving, false);
        if (type == f.Type) return;
        f.Type = type;
        if (type is 7 or 8) Turn(id, f, tick);
        layer.PlayType(id, type, tick, item: f.Item);
    }

    Vector3 Vertex(FinePos p) => geometry.Vertex(p.X, p.Y);
}
