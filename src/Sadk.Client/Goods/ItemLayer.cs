using System.Diagnostics;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Objects;
using Godot;

namespace Core.Game.Rendering.Goods;

/// <summary>
/// A visible good (<c>S2CG::Item</c>, 0x7c bytes, world-objects-rendering.md §2.1): its item type, its good, its world
/// transform, the pile it lies in, the character and bone it hangs on, its fall, and its batch slot.
/// </summary>
public sealed class ItemRecord
{
    public required long Id { get; init; }

    /// <summary>
    /// The good's name (<c>gp_setName</c>), which picks the item type and the stack layout.
    /// </summary>
    public required string Good { get; init; }

    /// <summary>
    /// The stack key (<c>Item +0x0c</c>: the good).
    /// </summary>
    public required int Key { get; init; }

    /// <summary>
    /// Null when the good has no item type or its model cannot be drawn (reported); the record still takes part in the
    /// pile and the attachments.
    /// </summary>
    public ItemVisual? Visual { get; init; }

    /// <summary>
    /// Placed by its owner, never by the per-frame update (<c>frozen</c>, +0x58: the building sites' items).
    /// </summary>
    public bool Frozen { get; init; }

    public Transform3D World { get; internal set; } = Transform3D.Identity;
    public ItemPile? Pile { get; internal set; }

    /// <summary>
    /// The character it hangs on (<c>attachCharacterId</c>, +0x5c), 0 none, and the bone (-1: the character's own transform).
    /// </summary>
    public long Character { get; internal set; }

    public int Bone { get; internal set; } = -1;

    /// <summary>
    /// <c>landed</c> (+0x64) and <c>fallVelocity</c> (+0x68): false while falling to the ground.
    /// </summary>
    public bool Landed { get; internal set; }

    public float FallVelocity { get; internal set; }

    /// <summary>
    /// <c>pileLatch</c> (+0x6c): the stack's direction was handed to the carrier that claimed it.
    /// </summary>
    public bool PileLatch { get; internal set; }

    /// <summary>
    /// The direction of the stack it lies in or last left, radians (<c>Item +0x70</c>, the return of <c>AddItem</c> /
    /// <c>RemoveItem</c>): what a carrier is turned to.
    /// </summary>
    public float StackAngle { get; internal set; }

    /// <summary>
    /// The package's carrier as the last holder update saw it (the logic package's carrier reference, <c>logicItem +0x28</c>
    /// with its id at +0x3c), 0 none: the second way <c>Item::GetCarrierCharacter</c> S 006d0950 finds a character.
    /// </summary>
    public long LogicCarrier { get; internal set; }

    /// <summary>
    /// The ship whose cargo holds it (<c>carrierShip</c>, +0x78), none: 0. An item on a ship is not drawn.
    /// </summary>
    public long Ship { get; internal set; }

    internal ItemBatch? Batch;
    internal bool Hidden;

    // a character's attached item while an override item is in its hands (SetOverrideItem S 006c7460: +0x14 cleared)
    internal bool Overridden;

    // a character's own attached item (InitAttachedItem S 006c7850; its record's +0x58 = 1, so Item::Update S 006d0720 skips
    // it): its visibility (+0x14) is set only by the events of ItemLayer.Attached, not every frame
    internal bool Attached;

    // the figure's visibility (CCharacter +0xc) as the item last saw it, for an attached item
    internal bool FigureVisible;

    // the record's +0x58 set by an owner that places it itself (a carrier's cargo in his boat, CharacterCarrier::Update
    // S 006c9250): Item::Update S 006d0720 leaves it where the owner put it
    internal bool Placed;
}

/// <summary>
/// core.game's goods layer (docs/remake/renderer.md §14, the map layer <c>core.game.items</c>, order 650, after the
/// characters so the bones it reads are this frame's): every visible good as an instance in a MultiMesh per (item type,
/// region), fed by <see cref="GoodsFeed"/>. It keeps the original's item manager (<c>S2CG::ItemMgr</c> S 0088d86c):
/// <list type="bullet">
/// <item><description>an <see cref="ItemPile"/> per flag; a package's item joins its flag's pile when the package is attached and
/// leaves it when detached (<c>Item::OnAddedToPile</c> S 006d0bd0, <c>OnRemovedFromPile</c> S 006d0c20);</description></item>
/// <item><description>the holder rule once per tick (<see cref="UpdateHolder"/>, <c>Item::UpdateCarrierAttachment</c> S 006d09b0):
/// a package in a hand hangs on its carrier's link bone, one on a ship is hidden;</description></item>
/// <item><description>per frame (<c>Item::Update</c> S 006d0720): an attached item takes <c>bone × character</c>, a released one
/// falls (<c>v -= dt × 0.981</c>) until it reaches the ground and then takes its slot;</description></item>
/// <item><description>the building sites' material piles (<see cref="SetScaffold"/>, <c>BuildingScaffold</c>).</description></item>
/// </list>
/// Pile visibility by the terrain block's exploration (<c>SetPilesVisibleInRect</c> S 0069c300): a region batch none of whose
/// blocks is revealed is hidden whole, and the item shader hides an item whose block is not revealed, by the item's own place
/// (renderer.md §4.5).
/// </summary>
public sealed partial class ItemLayer : IMapLayer
{
    /// <summary>
    /// The fall's acceleration in units per second squared (<c>Item::Update</c> S 006d0720: 0.981).
    /// </summary>
    public const float Gravity = 0.981f;

    readonly Dictionary<long, ItemRecord> records = new();
    readonly Dictionary<long, ItemPile> piles = new();
    readonly Dictionary<long, List<long>> scaffolds = new();
    readonly Dictionary<(int Type, (int, int) Region), ItemBatch> batches = new();
    // the emptied batches by their visual, kept for its next region (ItemBatch.Park)
    readonly Dictionary<ItemVisual, Stack<ItemBatch>> spare = new();
    readonly HashSet<ItemRecord> moving = new();
    readonly List<ItemRecord> scratch = new();
    // the item a character holds (CCharacter's override item, SetOverrideItem S 006c7460)
    readonly Dictionary<long, long> held = new();
    readonly Dictionary<string, int> keys = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> skipped = new(StringComparer.Ordinal);
    MapRenderer? renderer;
    MapData? map;
    ItemSettings? settings;
    ItemVisuals? visuals;
    int regionBlocks = 1;
    long nextScaffoldItem = -1;
    long frameTicks;

    public string Name => "core.game.items";

    /// <summary>
    /// The characters the items hang on; the renderer's (<see cref="ICharacterPlaces"/>) by default.
    /// </summary>
    public ICharacterPlaces? Characters { get; set; }

    /// <summary>
    /// The refined look of the piles (<see cref="ItemPile.PlaceMergedItems"/>); off: the original's.
    /// </summary>
    public bool PlaceMergedItems { get; set; }

    /// <summary>
    /// A character's held good changed (the item attached to it or taken from it): the character and the good's name, null
    /// for empty hands. <see cref="SettlerFeed.Hold"/> takes it for the animation choice.
    /// </summary>
    public event Action<long, string?>? HeldChanged;

    /// <summary>
    /// A stack's direction was handed to a character (<c>CCharacter +0x98</c> with the flag <c>+0x94</c> set; written by
    /// <c>Item::OnAddedToPile</c> S 006d0bd0, <c>OnRemovedFromPile</c> S 006d0c20 and the claim in
    /// <c>UpdateCarrierAttachment</c> S 006d09b0): the character and the angle in radians, the original's yaw. The character
    /// turns to it when it next plays the put-down or pick-up clip (slot types 7 and 8, <c>CCharacter::UpdateLogic</c>
    /// S 006909f0); <see cref="SettlerFeed.Face"/> takes it.
    /// </summary>
    public event Action<long, float>? DirectionHanded;

    public int Count => records.Count;
    public int PileCount => piles.Count;
    public int BatchCount => batches.Count;
    public IEnumerable<ItemRecord> Records => records.Values;
    public ItemSettings? Settings => settings;

    /// <summary>
    /// The visual of every item type (the goods and the settlers' tools), built now, while the match loads: its model, texture
    /// and material, whose shader is compiled with the first. Without it a type is built when it first shows, in the middle
    /// of a frame (40 ms for the first tool on integrated graphics). Yields each type's name; nothing without a shown map.
    /// </summary>
    public IEnumerable<string> Prepare()
    {
        if (settings is null || visuals is null) yield break;
        foreach (var type in settings.Types)
        {
            visuals.Get(type);
            yield return type.Name;
        }
    }

    public ItemRecord? Get(long id) => records.GetValueOrDefault(id);

    /// <summary>
    /// The pile of a flag, or null.
    /// </summary>
    public ItemPile? PileOf(long flag) => piles.GetValueOrDefault(flag);

    public void ProvideServices(RenderServices services)
    {
        services.Provide<IAttachedItems>(this);
        services.Provide<Characters.IPlacedItems>(this);
    }

    public void Show(MapRenderer r, MapData m)
    {
        renderer = r;
        map = m;
        regionBlocks = Math.Max(1, r.Settings.RegionBlocks);
        settings = r.Context.Shared(() => ItemSettings.Parse(r.Context.Document(ItemSettings.Path)));
        visuals = new ItemVisuals(r.Context, ShaderMap.Of(r.Context));
        Characters ??= r.Services.Get<ICharacterPlaces>();
        fog = r.Services.Get<FogOfWar.IFogOfWar>();
        if (fog is not null)
        {
            fogActive = fog.Active;
            fog.Changed += FogChanged;
        }
    }

    // the fog of war the batches are hidden by and whether it was drawn when they were last tested
    FogOfWar.IFogOfWar? fog;
    bool fogActive;

    // A batch is drawn while any terrain block its items lay on is drawn as revealed, hidden whole otherwise (renderer.md §4.5):
    // the original's piles follow their block (TerrainCell::SetVisible S 006b4f80 → ItemMgr::SetPilesVisibleInRect S 0069c300);
    // within a drawn batch the item shader hides each item by its own block.
    void ApplyFog(ItemBatch b) => b.SetFogHidden(fog is { Active: true } f && !b.Blocks.AnyShown(f));

    // blocks were revealed (only hidden batches can change) or the fog of war was switched (every batch)
    void FogChanged()
    {
        if (fog is null) return;
        bool all = fog.Active != fogActive;
        fogActive = fog.Active;
        foreach (var b in batches.Values)
            if (all || b.FogHidden) ApplyFog(b);
    }

    public void Clear()
    {
        if (fog is not null) fog.Changed -= FogChanged;
        fog = null;
        foreach (var b in batches.Values) b.Free();
        batches.Clear();
        foreach (var kept in spare.Values)
            foreach (var b in kept) b.Free();
        spare.Clear();
        records.Clear();
        piles.Clear();
        scaffolds.Clear();
        moving.Clear();
        held.Clear();
        visuals?.Free();
        visuals = null;
        map = null;
        Characters = null;
    }

    // ── items ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Creates the item of a good (<c>ItemMgr::CreateItemForLogicItem</c> S 0069def0, <c>CreateItemForGood</c> S 0069e0f0): its
    /// type is the <c>&lt;Item&gt;</c> of the good's name; a good without one gets a record without a visual, counted in the
    /// report (world-objects-rendering.md §3.1: 27 group goods have none). It starts at the identity, not landed, in no pile.
    /// False when no map is shown or the id is taken.
    /// </summary>
    public bool Create(long id, string good, bool frozen = false)
    {
        if (map is null || settings is null || records.ContainsKey(id)) return false;
        ItemVisual? visual = null;
        if (settings.TypeOf(good) is { } type) visual = visuals!.Get(type);
        else skipped[good] = skipped.GetValueOrDefault(good) + 1;
        if (!keys.TryGetValue(good, out int key)) keys[good] = key = keys.Count;
        records[id] = new ItemRecord { Id = id, Good = good, Key = key, Visual = visual, Frozen = frozen };
        return true;
    }

    /// <summary>
    /// Destroys an item (<c>ItemMgr::DestroyItem</c>, <c>Item::dtor</c> S 006d06a0): the character lets go of it, it leaves its
    /// pile (the items above move down) and its slot.
    /// </summary>
    public bool Destroy(long id)
    {
        if (!records.Remove(id, out var r)) return false;
        if (r.Character != 0) LetGo(r.Character, r.Id);
        if (r.Pile is { } pile)
        {
            pile.Remove(r.Id, r.Key, r.World);
            TakeWritten(pile);
        }
        moving.Remove(r);
        Unslot(r);
        return true;
    }

    // ── piles ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A flag's pile (<c>Scene::OnFlagCreated</c> S 00682ca0 → <c>CreatePileForFlag</c> S 0069c390) at its cell centre.
    /// </summary>
    public void AddPile(long flag, Vector3 cellCentre)
    {
        if (map is null || piles.ContainsKey(flag)) return;
        var g = map.Geometry;
        piles[flag] = new ItemPile(cellCentre, g.HeightAt)
        {
            PlaceMergedItems = PlaceMergedItems,
            Current = i => records.TryGetValue(i, out var r) ? r.World : null,
        };
    }

    /// <summary>
    /// The flag went: its pile goes; items still in it keep their place.
    /// </summary>
    public void RemovePile(long flag)
    {
        if (!piles.Remove(flag, out var pile)) return;
        foreach (var r in records.Values)
            if (r.Pile == pile) r.Pile = null;
    }

    /// <summary>
    /// <c>Item::OnAddedToPile</c> S 006d0bd0: the item joins the flag's pile (<see cref="ItemPile.Add"/>) and keeps the stack's
    /// direction. With a carrier (<see cref="CarrierOf"/>) the direction is handed to him (<see cref="DirectionHanded"/>) and the
    /// item stays in his hands until the holder update lets it fall; without one it takes its slot's transform at once
    /// (without landing, so a slot above the ground falls and snaps back, as in the original: <c>ApplySlotTransform</c>
    /// S 006ce970 leaves <c>landed</c> as it is). The item takes the pile's visibility (<c>AddItem</c> S 006cece0:
    /// <c>item.visible = pile.visible</c>), which in the remake is always shown (<see cref="ShowInPile"/>).
    /// </summary>
    public void AddToPile(long id, long flag)
    {
        if (!records.TryGetValue(id, out var r) || !piles.TryGetValue(flag, out var pile)) return;
        r.StackAngle = pile.Add(id, r.Key, shapeOf ??= ShapeOf, r);
        TakeWritten(pile);
        r.Pile = pile;
        r.PileLatch = false;
        ShowInPile(r);
        if (CarrierOf(r) is var carrier and not 0)
        {
            DirectionHanded?.Invoke(carrier, r.StackAngle);
            return;
        }
        ApplySlot(r);
        if (!r.Landed) moving.Add(r);
    }

    /// <summary>
    /// <c>Item::OnRemovedFromPile</c> S 006d0c20: the item leaves its pile (<see cref="ItemPile.Remove"/>: the items above move
    /// down, it takes the top slot's transform); the direction of the stack it left goes to its carrier, if it has one.
    /// </summary>
    public void RemoveFromPile(long id)
    {
        if (!records.TryGetValue(id, out var r) || r.Pile is not { } pile) return;
        r.StackAngle = pile.Remove(id, r.Key, r.World);
        TakeWritten(pile);
        r.Pile = null;
        if (CarrierOf(r) is var carrier and not 0) DirectionHanded?.Invoke(carrier, r.StackAngle);
    }

    /// <summary>
    /// <c>Item::GetCarrierCharacter</c> S 006d0950: the character the item hangs on, else the package's carrier (one that claimed
    /// it lying on a flag counts), else 0.
    /// </summary>
    public static long CarrierOf(ItemRecord r) => r.Character != 0 ? r.Character : r.LogicCarrier;

    // the shape of an item's stack as the pile asks it (only when a stack opens), one delegate for the layer's life
    Func<ItemRecord, PileShape>? shapeOf;

    PileShape ShapeOf(ItemRecord r) =>
        new(r.Visual?.Bounds.Size ?? Vector3.Zero, settings!.LayoutOf(r.Good), settings.Distance ?? 0);

    /// <summary>
    /// An item of a pile is shown. The original's pile has a visible flag, its terrain block's (in the view and revealed): it
    /// goes to every item the pile takes (<c>ItemPile::AddItem</c> S 006cece0) and, whenever the block's visibility changes, to
    /// every item lying in it (<c>TerrainCell::SetVisible</c> S 006b4f80 → <c>ItemMgr::SetPilesVisibleInRect</c> S 0069c300 →
    /// <c>ItemPile::SetVisible</c> S 006ce880). An item that hung on a carrier who was not drawn (off screen) keeps that
    /// carrier's hidden flag after he lets go (<c>Item::AttachToCharacter</c> S 006d0830 leaves it), until its block comes
    /// into view again. The remake's piles are culled by Godot and their blocks' exploration is the item shader's
    /// (renderer.md §4.5), so a pile is always shown here: an item it takes, or one let go into it, drops the carrier's
    /// hidden flag at once, which looks the same as the original once the pile is in view.
    /// </summary>
    void ShowInPile(ItemRecord r)
    {
        if (!r.Hidden || r.Pile is null) return;
        r.Hidden = false;
        Refresh(r);
    }

    // the transforms the pile wrote (shifted items, the removed one)
    void TakeWritten(ItemPile pile)
    {
        foreach (var (id, t) in pile.WrittenMap)
            if (records.TryGetValue(id, out var r)) SetWorld(r, t);
        pile.ClearWritten();
    }

    // ApplySlotTransform S 006ce970; an item in no slot keeps its transform (the original reads stack -1 then)
    void ApplySlot(ItemRecord r)
    {
        if (r.Pile is { } p && p.TryFind(r.Id, out int s, out int slot)) SetWorld(r, p.SlotTransform(s, slot));
    }

    // ── holders ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Item::UpdateCarrierAttachment</c> S 006d09b0, once per tick for every item of a package: <paramref name="lying"/> the
    /// package lies on a flag (<c>placedOnFlag</c>), <paramref name="carrier"/> the settler that carries or claimed it (0 none),
    /// <paramref name="ship"/> the ship whose cargo holds it (0 none).
    /// <list type="bullet">
    /// <item><description>Bound to a character: kept while the package is not lying, not on a ship and still that character's;
    /// on a ship it moves to the ship; otherwise it is let go (and falls).</description></item>
    /// <item><description>Bound to a ship: kept while not lying, without a carrier and on that ship.</description></item>
    /// <item><description>Bound to neither: not lying with a carrier, it hangs on the carrier's link bone (the settler definition's
    /// <c>link</c>, <c>SLOT_HandR</c> by default; the ox's <c>&lt;Donkey link&gt;</c>); without one it goes on the ship, if any.
    /// Lying with a carrier that claimed it, the stack direction is handed to him once (<c>pileLatch</c>,
    /// <see cref="DirectionHanded"/>).</description></item>
    /// </list>
    /// A change of binding takes effect the next tick, as in the original (the decision reads the bindings before the tick's
    /// changes). True when the call changed something of the item (its logic carrier, its binding, the latch): the next call
    /// with the same holder may then change it again; false when it left the item as it was, and so will every later call
    /// until the holder or the item's pile changes (the rule reads nothing else).
    /// </summary>
    public bool UpdateHolder(long id, bool lying, long carrier, long ship)
    {
        if (!records.TryGetValue(id, out var r)) return false;
        bool changed = r.LogicCarrier != carrier;
        r.LogicCarrier = carrier;
        long character = r.Character, onShip = r.Ship;
        int bone = -1;
        bool keepFields = false;
        if (character == 0)
        {
            if (onShip != 0)
            {
                if (!lying && carrier == 0)
                {
                    if (ship != onShip)
                    {
                        r.Ship = onShip = 0;
                        changed = true;
                    }
                }
                else
                {
                    onShip = 0;
                    keepFields = true;
                }
            }
        }
        else
        {
            if (!lying && ship == 0 && carrier == character) { }
            else
            {
                if (ship != 0) onShip = ship;
                character = 0;
            }
        }
        if (r.Character == 0 && r.Ship == 0 && !keepFields)
        {
            if (!lying)
            {
                if (carrier == 0) onShip = ship;
                else
                {
                    character = carrier;
                    if (Characters?.LinkBone(carrier) is { } link) bone = link;
                }
            }
            else if (carrier != 0 && !r.PileLatch && r.Pile is not null)
            {
                r.PileLatch = true;
                changed = true;
                DirectionHanded?.Invoke(carrier, r.StackAngle);
            }
        }
        if (r.Character != character)
        {
            Attach(r, character, bone);
            changed = true;
        }
        if (onShip != r.Ship)
        {
            r.Ship = onShip;
            changed = true;
            Refresh(r);
        }
        return changed;
    }

    // Item::AttachToCharacter S 006d0830: the old character lets go (the item takes its attached transform one last time, then
    // the identity rotation at that place, not landed: it falls); the new one takes it, landed and the fall cleared
    void Attach(ItemRecord r, long character, int bone)
    {
        // a change of holder ends a carrier's placement of his cargo [deviation: the original's +0x58 stays set when the cargo
        // leaves the hands on the boat, which its carriers never do]
        if (r.Character != character) r.Placed = false;
        if (r.Character != 0)
        {
            // the last attached transform only while the character still holds this item (its override item, +0x1c); the
            // original reads the bone of a character that is not drawn too, the remake keeps the item's last drawn place then
            // (TryAttachment), which only an item off screen can show
            if (held.TryGetValue(r.Character, out long holding) && holding == r.Id && Characters is { } c
                && c.TryAttachment(r.Character, r.Bone, out var last)) SetWorld(r, last);
            LetGo(r.Character, r.Id);
            r.Character = 0;
            r.Bone = -1;
        }
        if (character != 0)
        {
            if (bone != -1) r.Bone = bone;
            r.Landed = false;
            r.FallVelocity = 0;
            r.Character = character;
            held[character] = r.Id;
            HeldChanged?.Invoke(character, r.Good);
            moving.Add(r);
        }
        else
        {
            SetWorld(r, new Transform3D(Basis.Identity, r.World.Origin));
            r.Landed = false;
            r.FallVelocity = 0;
            moving.Add(r);
            // let go into its pile: shown as the pile is (ShowInPile)
            ShowInPile(r);
        }
        Refresh(r);
    }

    // the character's override item is cleared only while it still is this item (CCharacter::ResetIfTargetMatches)
    void LetGo(long character, long item)
    {
        if (!held.TryGetValue(character, out long h) || h != item) return;
        held.Remove(character);
        HeldChanged?.Invoke(character, null);
    }

    // ── building sites ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// A construction site's material pile, rebuilt (<c>BuildingScaffold::RebuildIfSourceChanged</c> S 006d82f0: every item
    /// destroyed, then one frozen item per unit of each good with a count above 0, in the stock's order, laid out by
    /// <see cref="ScaffoldLayout"/>); an empty stock list removes it. <paramref name="origin"/> is
    /// <see cref="ScaffoldLayout.Origin"/>.
    /// </summary>
    public void SetScaffold(long building, Vector3 origin, IReadOnlyList<(string Good, int Count)> stock)
    {
        RemoveScaffold(building);
        if (map is null || settings is null) return;
        var ids = new List<long>();
        var stacks = new List<(Vector3 Size, int Count)>();
        var goods = new List<string>();
        foreach (var (good, count) in stock)
        {
            if (count <= 0) continue;
            var visual = settings.TypeOf(good) is { } type ? visuals!.Get(type) : null;
            if (visual is null) skipped[good] = skipped.GetValueOrDefault(good) + 1;
            stacks.Add((visual?.Bounds.Size ?? Vector3.Zero, count));
            goods.Add(good);
        }
        var layout = ScaffoldLayout.Layout(origin, stacks, map.Geometry.HeightAt);
        for (int s = 0; s < layout.Count; s++)
            foreach (var p in layout[s])
            {
                long id = nextScaffoldItem--;
                Create(id, goods[s], frozen: true);
                var r = records[id];
                r.Landed = true;
                SetWorld(r, new Transform3D(Basis.Identity, p));
                ids.Add(id);
            }
        scaffolds[building] = ids;
    }

    /// <summary>
    /// The site's material pile goes (the construction ended, <c>BuildingScaffold::Destroy</c>).
    /// </summary>
    public void RemoveScaffold(long building)
    {
        if (!scaffolds.Remove(building, out var ids)) return;
        foreach (var id in ids) Destroy(id);
    }

    /// <summary>
    /// The items of a site's material pile.
    /// </summary>
    public IReadOnlyList<long> ScaffoldOf(long building) => scaffolds.GetValueOrDefault(building) ?? (IReadOnlyList<long>)Array.Empty<long>();

    // ── per frame ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// <c>Item::Update</c> S 006d0720 for the items that move: an attached one takes its bone's transform, hidden while its
    /// character is not drawn; a released one falls by the presentation clock's step until the ground is not below it, then
    /// lands in its slot (an item in no slot stays where it landed). Then the changed batches upload.
    /// </summary>
    public void Frame(double delta)
    {
        if (renderer is null || map is null) return;
        long start = Stopwatch.GetTimestamp();
        float dt = (float)delta;
        scratch.Clear();
        scratch.AddRange(moving);
        foreach (var r in scratch)
        {
            if (r.Frozen) { moving.Remove(r); continue; }
            if (r.Placed) continue;
            if (r.Character != 0)
            {
                var t = Transform3D.Identity;
                bool shown = Characters is not null && Characters.TryAttachment(r.Character, r.Bone, out t);
                if (shown) SetWorld(r, t);
                if (r.Attached)
                {
                    FigureVisibilityChanged(r, FigureDrawn(r));
                    continue;
                }
                if (shown == r.Hidden)
                {
                    r.Hidden = !shown;
                    Refresh(r);
                }
                continue;
            }
            if (r.Ship != 0 || r.Landed) { moving.Remove(r); continue; }
            var o = r.World.Origin;
            if (map.Geometry.HeightAt(o.X, o.Z) < o.Y)
            {
                r.FallVelocity -= dt * Gravity;
                o.Y += r.FallVelocity * dt;
                SetWorld(r, new Transform3D(r.World.Basis, o));
                continue;
            }
            r.FallVelocity = 0;
            r.Landed = true;
            ApplySlot(r);
            moving.Remove(r);
        }
        var scenario = renderer.GetWorld3D().Scenario;
        foreach (var b in batches.Values)
        {
            if (b.FogStale) ApplyFog(b);
            b.Flush(scenario);
        }
        frameTicks += Stopwatch.GetTimestamp() - start;
    }

    public void Report(List<string> lines)
    {
        if (map is null) return;
        int attached = records.Values.Count(r => r.Character != 0), piled = records.Values.Count(r => r.Pile is not null);
        lines.Add($"goods: {records.Count} items ({piled} in {piles.Count} piles, {attached} in hands, {scaffolds.Values.Sum(s => s.Count)} on sites), "
                  + $"{batches.Count} batches" + (fog is { Active: true } ? $", {batches.Values.Count(b => b.FogHidden)} hidden whole by the fog of war" : ""));
        if (skipped.Count > 0)
            lines.Add("  goods without an item type, not drawn: " + string.Join(", ", skipped.Select(s => $"{s.Key} ({s.Value})")));
        foreach (var p in settings?.Problems ?? new List<string>()) lines.Add("  " + p);
        foreach (var l in visuals?.Log ?? new List<string>()) lines.Add("  " + l);
    }

    // ── slots ───────────────────────────────────────────────────────────────────────────────────────────────────────────

    void SetWorld(ItemRecord r, Transform3D t)
    {
        r.World = t;
        if (r.Batch is not { } b) { Refresh(r); return; }
        if (RegionOf(t.Origin) != b.Region) { Unslot(r); Refresh(r); return; }
        b.SetTransform(r.Id, t);
    }

    // the item holds a slot exactly when it has a visual, is not hidden with its character and is not on a ship
    void Refresh(ItemRecord r)
    {
        bool want = r.Visual is not null && !r.Hidden && !r.Overridden && r.Ship == 0 && records.ContainsKey(r.Id);
        if (!want) { Unslot(r); return; }
        if (r.Batch is not null) return;
        var key = (r.Visual!.Type.Index, RegionOf(r.World.Origin));
        if (!batches.TryGetValue(key, out var b))
        {
            if (spare.TryGetValue(r.Visual, out var kept) && kept.TryPop(out b)) b.Reuse(key.Item2);
            else b = new ItemBatch(r.Visual, key.Item2, map!.Geometry.FogBlocksAt);
            batches[key] = b;
        }
        b.Add(r.Id, r.World);
        r.Batch = b;
    }

    void Unslot(ItemRecord r)
    {
        if (r.Batch is not { } b) return;
        b.Remove(r.Id);
        r.Batch = null;
        if (b.Count > 0) return;
        // the last item left: set aside, not freed (a site's pile is rebuilt whole at every change of its stock, and its
        // batch would be freed and made again each time)
        batches.Remove((b.Visual.Type.Index, b.Region));
        b.Park();
        if (!spare.TryGetValue(b.Visual, out var kept)) spare[b.Visual] = kept = new Stack<ItemBatch>();
        kept.Push(b);
    }

    (int X, int Y) RegionOf(Vector3 p) => map!.Geometry.RegionOf(p, regionBlocks);
}
