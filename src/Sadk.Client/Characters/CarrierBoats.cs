using Core.Game.Rendering.Particles;
using Godot;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The boats of the water streets and the carriers who row them (animation-models.md §3.10, §3.13), the carrier's render
/// logic as <see cref="SettlerFeed"/> runs it every logic tick and its attached-item part every frame:
/// <list type="bullet">
/// <item><description>A drawn water street (<c>S2CG::WaterStreet::ctorFromRoute</c> S 006d22d0 → <c>InitBoatResources</c>
/// S 006d2050) has one boat: the item of the good named <c>Boat</c> (<c>items.xml</c> <c>GO_Boat01.KEX</c>), made hidden and
/// placed by its owner (record <c>+0x14</c> = 0, <c>+0x58</c> = 1), its draft the smallest extent of the item type's box;
/// and a paddle, <c>[data]\items\GO_Paddle01.GR2</c> drawn with <c>GO_Warez02.dds</c>, shown only while a carrier rows
/// (<c>SetBoatVisible</c> S 006d1ea0). Both go with the street (<c>ReleaseBoat</c> S 006d1f00).</description></item>
/// <item><description>Every tick (<c>CharacterCarrier::Update</c> S 006c9250, after the settler part): on water
/// (<c>CharacterMovement_IsOnWaterTile</c> S 006c8e80: the drawn street the figure walks is a water street, or its logic
/// cell has the water bit 0x4), the carrier's street (<c>Carrier::GetStreetCached</c> S 0065a6c0) found among the drawn
/// water streets gives the boat and its draft and starts the <c>BoatFX</c> emitter not emitting. He takes the boat unless the
/// movement's path-end flag (<c>+0x135</c>, set by <c>StepAlongSpline</c> S 006c4d90 in the first half of the spline's first
/// segment and the second half of its last) is set or the ground under the drawn position is above the sea level. On the
/// change: boarding, the item in his hands becomes the cargo, placed by him (<c>+0x58</c> = 1), and the selection key A
/// becomes the boat's good; leaving, the cargo goes back to his hands and key A becomes its good (none without cargo).
/// The bob is <c>sin(phase) × 0.15 + 0.3</c>. In the boat: the paddle shows, the figure stops following the terrain
/// (<c>+0x134</c> = 0), its height target is <c>draft × bob</c>, the phase advances by <c>seconds × 0.7 × 2π</c>
/// (S 00882840), and the animation type is <c>4 + moving</c> (<c>WorkLoop0Boat</c>, <c>WorkLoop1Boat</c>), looped. Wading:
/// the paddle goes, the figure follows the terrain, its height target is <c>max(0, draft × bob + sea − ground)</c> under its
/// logic position, and the type is left to the swim test (-1). Off water the boat is dropped and the height target is 0
/// (not while dying, state 5).</description></item>
/// <item><description>Every frame (<c>CharacterCarrier::UpdateAttachedItem</c> S 006c8ee0): in the boat, the boat item at the
/// figure's matrix shifted by <c>boatOffset</c> (x, z, turned with the figure) and lowered by <c>draft × 0.7</c>, shown as the
/// figure is; the <c>BoatFX</c> emitter there; the cargo at <c>goodOffset</c> turned by <c>goodRotation</c> degrees about
/// the figure's up axis. With a boat, the paddle at the figure's link bone while a clip plays, and <c>BoatFX</c> emits
/// while the figure moves in the boat. The boat item is not hidden when he leaves it: it stays where he left it.</description></item>
/// </list>
/// A street removed drops the boat of every carrier on it (<c>CCharacter::OnRouteRemoved</c> S 00690650 →
/// <c>CharacterCarrier::ClearTargetIfMatches</c> S 006c8d80: draft 0, key A none, out of the boat; the terrain flag and the
/// height target are left).
/// </summary>
public sealed class CarrierBoats(CharacterLayer layer, CharacterEvasion evasion, MapGeometry geometry)
{
    /// <summary>
    /// The good of the water streets' boat: the 4-character name <c>WaterStreet::InitBoatResources</c> S 006d2050 looks up in
    /// the goods' name table (S 007fbd48; <c>Goods.lua</c> <c>gp_setName(boat, "Boat")</c>).
    /// </summary>
    public const string BoatGood = "Boat";

    /// <summary>
    /// The paddle's model and texture, literal paths of <c>WaterStreet::InitBoatResources</c> S 006d2050.
    /// </summary>
    public const string PaddleModel = @"[data]\items\GO_Paddle01.GR2", PaddleTexture = @"[data]\items\GO_Warez02.dds";

    // the exe's defaults of the <Characters> attributes (S 00881704, S 0088170c, S 008816ec)
    static readonly float[] DefaultBoatOffset = { -0.35f, 0.5f }, DefaultGoodOffset = { -0.5f, 0.35f };
    const float DefaultGoodRotation = 10.0f;
    // the bob's phase step per second: 0.7 × the float 2π at S 00882840
    const float TwoPi = 6.2831855f;

    sealed class WaterStreet
    {
        public long BoatItem, Paddle;
        public float Draft;
        public bool HasBoat, PaddleShown;
    }

    sealed class Rower
    {
        public long Boat = -1;
        public float Draft, BobPhase;
        public bool OnBoat, Cargo;
        public IEffectHandle? Fx;
    }

    readonly Dictionary<long, WaterStreet> streets = new();
    readonly Dictionary<long, Rower> rowers = new();
    long nextItem = long.MinValue / 2;

    /// <summary>
    /// The placed items (core.game's goods layer); null: no boat is drawn and no carrier rows.
    /// </summary>
    public IPlacedItems? Items { get; set; }

    /// <summary>
    /// The streets' looks by number: a street whose look has a boat gets one (the base game's four looks unless the feeds
    /// set the match's).
    /// </summary>
    public Streets.StreetLookTable StreetLooks { get; set; } = Streets.StreetLookTable.BaseGame;

    /// <summary>
    /// The particle effects (<c>BoatFX</c>); null: none.
    /// </summary>
    public IParticles? Particles { get; set; }

    /// <summary>
    /// Whether a logic cell has the water bit 0x4 (<see cref="GridBits.Water"/>), where no <see cref="Grids"/> are given;
    /// null: none has.
    /// </summary>
    public Func<MapPos, bool>? WaterCell { get; set; }

    /// <summary>
    /// The grids the logic cells' water bit 0x4 (<see cref="GridBits.Water"/>) is read from (in a match the grid mirror, which
    /// the records' patches keep), asked once per record (<see cref="NewRecord"/>); null: <see cref="WaterCell"/> answers.
    /// </summary>
    public Func<IMapView?>? Grids { get; set; }

    /// <summary>
    /// The plain path: the <see cref="Grids"/> asked at every cell, as the record consumers' equivalence test's reference
    /// (<c>Renderer/ConsumerEquivalenceTests</c>). Off in the game.
    /// </summary>
    public bool Plain { get; init; }

    // the grids as asked for the record being applied (NewRecord)
    IMapView? grid;
    bool gridAsked;

    /// <summary>
    /// A record is applied: the <see cref="Grids"/> are asked again at the next cell (the feed calls it with every record).
    /// </summary>
    public void NewRecord() => gridAsked = false;

    /// <summary>
    /// The water streets with a boat drawn.
    /// </summary>
    public int Count => streets.Count;

    /// <summary>
    /// A street was attached (<c>StreetSet::AddStreetFromRoute</c> S 0069f570): a water street of two cells or more is drawn
    /// with its boat.
    /// </summary>
    public void StreetAdded(StreetAdded street)
    {
        if (!StreetLooks.Of(street.StreetType).Boat || street.Path.Count < 2 || streets.ContainsKey(street.Id.Value)) return;
        var w = new WaterStreet { BoatItem = nextItem++, Paddle = nextItem++ };
        if (Items is { } items && items.CreatePlaced(w.BoatItem, BoatGood))
        {
            w.HasBoat = true;
            // boatSize: the smallest extent of the item type's box (AABB::GetSize of the type record +0x44)
            if (items.BoundsOf(w.BoatItem) is { } box) w.Draft = MathF.Min(box.Size.X, MathF.Min(box.Size.Y, box.Size.Z));
            items.CreateModel(w.Paddle, PaddleModel, PaddleTexture);
        }
        streets[street.Id.Value] = w;
    }

    /// <summary>
    /// A street went: its boat and paddle go, and the carriers on it leave their boat (<c>ClearTargetIfMatches</c> S 006c8d80).
    /// </summary>
    public void StreetRemoved(long street, Action<long, string?> keyA)
    {
        if (!streets.Remove(street, out var w)) return;
        foreach (var (id, r) in rowers)
        {
            if (r.Boat != street) continue;
            r.Draft = 0f;
            r.OnBoat = false;
            r.Boat = -1;
            if (r.Cargo) Items?.PlaceHeld(id, false);
            r.Cargo = false;
            keyA(id, null);
        }
        Items?.DestroyPlaced(w.BoatItem);
        Items?.DestroyPlaced(w.Paddle);
    }

    /// <summary>
    /// A carrier's figure went: its emitter stops and is let go (<c>CharacterCarrier::dtor</c> S 006c8cd0:
    /// <c>Particles::Stop(true)</c> on the <c>BoatFX</c> at <c>+0x60</c>, then the handle's destructor), its particles in
    /// flight finish.
    /// </summary>
    public void Remove(long id)
    {
        if (!rowers.Remove(id, out var r)) return;
        if (Live(r.Fx) is { } fx) Particles?.Stop(fx, true);
    }

    /// <summary>
    /// What <c>CharacterCarrier::Update</c> S 006c9250 hands back: the animation type (-1 none, the settler's own choice),
    /// whether selection key A changed and to what.
    /// </summary>
    public readonly record struct Result(int Type, bool KeyChanged, string? KeyA);

    /// <summary>
    /// <c>CharacterCarrier::Update</c> S 006c9250 for one carrier in a logic tick (see the class): <paramref name="moving"/>
    /// the logic movement's step runs, <paramref name="holding"/> the good in his hands (none: null),
    /// <paramref name="dying"/> state 5, <paramref name="cell"/> his logic cell, <paramref name="street"/> the street his
    /// movement refers to (<see cref="SettlerRenderInputs.CarrierStreet"/>, −1 for none).
    /// </summary>
    public Result Update(long id, bool moving, string? holding, bool dying, MapPos cell, long street, float seconds)
    {
        if (!rowers.TryGetValue(id, out var r)) rowers[id] = r = new Rower();
        if (!OnWaterTile(id, cell))
        {
            r.Draft = 0f;
            r.OnBoat = false;
            r.Boat = -1;
            if (!dying) evasion.SetHeight(id, 0f);
            return new Result(-1, false, null);
        }
        if (street < 0 || !streets.TryGetValue(street, out var boat))
        {
            r.Boat = -1;
            r.OnBoat = false;
            return new Result(-1, false, null);
        }
        r.Draft = boat.Draft;
        r.Boat = street;
        // the carrier holds his wake while he lives (paused, the particle layer parks it); one freed under him (the shown map
        // cleared) is started again
        if (Live(r.Fx) is null && Particles is { } particles && layer.Get(id) is { } record)
        {
            r.Fx = particles.Start("BoatFX", null, record.Current.Drawn);
            r.Fx?.SetEmitting(false, layer.PresentationTime);
        }
        if (!boat.HasBoat) return new Result(-1, false, null);
        bool useBoat = !evasion.AtPathEnd(id);
        if (useBoat && layer.Get(id) is { } drawn)
        {
            var at = drawn.Current.Drawn;
            if (geometry.WaterY < geometry.HeightAt(at.X, at.Z)) useBoat = false;
        }
        if (holding is null && r.Cargo) r.Cargo = false;
        bool keyChanged = false;
        string? keyA = null;
        if (useBoat != r.OnBoat)
        {
            keyChanged = true;
            if (!r.OnBoat)
            {
                r.Cargo = holding is not null && Items?.PlaceHeld(id, true) == true;
                keyA = BoatGood;
            }
            else if (r.Cargo)
            {
                Items?.PlaceHeld(id, false);
                keyA = holding;
                r.Cargo = false;
            }
            r.OnBoat = useBoat;
        }
        float bob = MathF.Sin(r.BobPhase) * 0.15f + 0.3f;
        if (r.OnBoat)
        {
            boat.PaddleShown = true;
            Items?.SetVisible(boat.Paddle, true);
            evasion.SetSnapToTerrain(id, false);
            evasion.SetHeight(id, r.Draft * bob);
            r.BobPhase = seconds * 0.7f * TwoPi + r.BobPhase;
            return new Result(moving ? 5 : 4, keyChanged, keyA);
        }
        boat.PaddleShown = false;
        Items?.SetVisible(boat.Paddle, false);
        evasion.SetSnapToTerrain(id, true);
        var logic = evasion.LogicPosition(id) ?? layer.Get(id)?.Current.Position ?? Vector3.Zero;
        float height = r.Draft * bob + geometry.WaterY - geometry.HeightAt(logic.X, logic.Z);
        evasion.SetHeight(id, MathF.Max(0f, height));
        return new Result(-1, keyChanged, keyA);
    }

    // CharacterMovement_IsOnWaterTile S 006c8e80: the walk's drawn street is a water street (its virtual +0x10), else the
    // logic cell's water bit
    bool OnWaterTile(long id, MapPos cell) =>
        streets.Count > 0 && streets.ContainsKey(evasion.StreetOf(id)) || cell.X >= 0 && WaterAt(cell);

    // the logic cell's water bit: from the grids as asked for the record, else WaterCell
    bool WaterAt(MapPos cell)
    {
        if (Grids is not { } grids) return WaterCell?.Invoke(cell) == true;
        if (Plain || !gridAsked)
        {
            grid = grids();
            gridAsked = true;
        }
        return grid is { } map && map.InMap(cell) && (map.GridStates[cell.Y * map.Width + cell.X] & GridBits.Water) != 0;
    }

    /// <summary>
    /// <c>CharacterCarrier::UpdateAttachedItem</c> S 006c8ee0 for every carrier with a boat, after the characters' frame (see
    /// the class).
    /// </summary>
    public void Frame(Func<long, bool> moving)
    {
        if (Items is not { } items) return;
        var settings = layer.Library?.Settings;
        var boatOffset = settings?.BoatOffset ?? DefaultBoatOffset;
        var goodOffset = settings?.GoodOffset ?? DefaultGoodOffset;
        float goodRotation = (settings?.GoodRotation ?? DefaultGoodRotation) * 0.017453292f;
        double now = layer.PresentationTime;
        foreach (var (id, r) in rowers)
        {
            if (r.Boat < 0 || !streets.TryGetValue(r.Boat, out var street)) continue;
            if (r.OnBoat)
            {
                if (layer.TryAttachment(id, -1, out var figure))
                {
                    // the offsets are the original's local (x, z): Godot's local (x, -z)
                    var boat = figure;
                    boat.Origin += figure.Basis * new Vector3(boatOffset[0], 0f, -boatOffset[1]);
                    boat.Origin = boat.Origin with { Y = boat.Origin.Y - r.Draft * 0.7f };
                    items.Place(street.BoatItem, boat, true);
                    Live(r.Fx)?.TurnTo(boat);
                    if (r.Cargo)
                        items.PlaceHeldAt(id, new Transform3D(figure.Basis * new Basis(Vector3.Up, -goodRotation),
                            figure.Origin + figure.Basis * new Vector3(goodOffset[0], 0f, -goodOffset[1])));
                }
                // the boat takes the figure's visibility (CCharacter +0xc)
                else items.SetVisible(street.BoatItem, false);
            }
            // the paddle at the link bone (the constructor's boatBoneIndex, S 006c9150) while a clip plays
            if (layer.LinkBone(id) is >= 0 and var bone && layer.Get(id) is { ClipIndex: >= 0 }
                && layer.TryAttachment(id, bone, out var hand))
                items.Place(street.Paddle, hand, street.PaddleShown);
            Live(r.Fx)?.SetEmitting(moving(id) && r.OnBoat, now);
        }
    }

    // the emitter while Godot still holds it, else none
    static IEffectHandle? Live(IEffectHandle? e) => e is { Alive: true } ? e : null;
}

/// <summary>
/// Items their owner places itself (core.game's goods layer): an item of a good or a model, in no pile, hidden until shown;
/// and the item in a character's hands, taken from its bone while its owner places it (the record's <c>+0x58</c>).
/// </summary>
public interface IPlacedItems
{
    /// <summary>
    /// The item of a good, hidden, placed by its owner (<c>ItemMgr::CreateItemForGood</c>, <c>+0x14</c> = 0, <c>+0x58</c> = 1);
    /// false when no map is shown or the id is taken.
    /// </summary>
    bool CreatePlaced(long id, string good);

    /// <summary>
    /// A model drawn like an item with a texture of its own, hidden; false when it cannot be drawn.
    /// </summary>
    bool CreateModel(long id, string mesh, string? texture);

    /// <summary>
    /// The model-space box of an item's visual, null without one.
    /// </summary>
    Aabb? BoundsOf(long id);

    /// <summary>
    /// Places a placed item and shows or hides it.
    /// </summary>
    void Place(long id, Transform3D world, bool visible);

    /// <summary>
    /// Shows or hides a placed item where it is.
    /// </summary>
    void SetVisible(long id, bool visible);

    /// <summary>
    /// The item in a character's hands is placed by its owner (true) or hangs on the bone again (false); false when the
    /// character holds none.
    /// </summary>
    bool PlaceHeld(long character, bool placed);

    /// <summary>
    /// Places the item in a character's hands while its owner places it.
    /// </summary>
    void PlaceHeldAt(long character, Transform3D world);

    /// <summary>
    /// Destroys a placed item.
    /// </summary>
    void DestroyPlaced(long id);

}
