using Sadk.Engine;
using Core.Game.Entities;
using Godot;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the world tooltip says for the thing under the mouse: its text (localised; empty for none), whether it is an own
/// object (the original then selects mouse cursor 2, the same picture as cursor 0 in the shipped <c>cursors.xml</c>), and an
/// own soldier, for which the original shows the rich soldier tooltip instead.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct HoverTip(string Text, bool OwnObject, EntityId Soldier)
{
    public static HoverTip None => new("", false, EntityId.None);
}

/// <summary>
/// The texts of the world hover tooltip (<c>nMenu::Game::UpdateWorldHoverTooltip</c> S 005ef740, read in the binary; ingame-ui.md
/// §3.4): the sources of <see cref="HoverTips.Registry"/> asked in their order, the first that answers gives the tip. The base
/// game's sources, the original's tests in its order:
/// <list type="number">
/// <item><description><c>core.game.hover.settler</c> (100): the local player's settler under the mouse
/// (<c>Cursor_PickRayAtMousePixel</c> S 00787980, a foreign one counts as none): a worker, builder or specialist shows its
/// profession's name, a carrier <c>!Carrier</c>, a soldier the soldier tooltip (<see cref="HoverTip.Soldier"/>), any other type
/// nothing; nothing further is tested;</description></item>
/// <item><description><c>core.game.hover.flag</c> (200): a flag of the local player on the cursor cell
/// (<c>NNet::System::FindFlagAt</c>): <c>!Flag</c>;</description></item>
/// <item><description><c>core.game.hover.building</c> (300): a building under the mouse (<c>PickVisibleEntityAtMouse</c>
/// S 00787cc0), else one on or next to the cursor cell that has a render instance (<c>PickSelectableEntityAtCell</c> S 00787f40),
/// of any owner: its name, then a space and <c>!(Construction stopped)</c> or <c>!(Under construction)</c> while it is a site
/// (paused or not), else, when its type has a productivity (<c>BuildingProperty::HasProductivity</c> S 005575e0: the flag set and
/// the type plants or makes a good in slot 0), a space, the productivity in percent truncated and at least 0, and
/// <c>%</c>;</description></item>
/// <item><description><c>core.game.hover.ship</c> (400): a ship under the mouse (<c>PickShipAtMouse</c> S 00787a30): the local
/// player's names itself (<c>NNavy::Ship::GetNameKey</c> S 005bb8b0, translated; an own object), another player's gives no text,
/// and the sign is then not looked for;</description></item>
/// <item><description><c>core.game.hover.sign</c> (500): a sign on the cursor cell (<c>NDoodads::System::FindDoodadAtCell(cell,
/// 1)</c> S 00543dc0: a temporary doodad of type 1 on the cell's sample vertex): its name.</description></item>
/// </list>
/// Names go through the text tables (<c>Localization::GetText</c> S 00496070); the building's text is put together from
/// translated parts, as the original's stream does.
/// </summary>
public static class HoverTipRules
{
    [ThreadStatic] static List<EntityId>? doodads;

    /// <summary>
    /// The sign doodad on a cell (<c>DoodadSystem::FindAtCell</c> with the sign type): a doodad of the sign type whose position is
    /// the cell's sampled vertex, read through the doodads' entity views.
    /// </summary>
    [ReadsWorld]
    static DoodadDef? SignAt(IWorldView world, MapPos cell)
    {
        var at = cell.SampleVertex;
        var ids = doodads ??= new List<EntityId>();
        ids.Clear();
        world.Query(EntityKind.Doodad, new GridRect(cell.X - 1, cell.Y - 1, cell.X + 1, cell.Y + 1), ids);
        foreach (var id in ids)
            if (world.TryGet<IEntityView>(id, out var e) && e.FinePos == at && e.Type?.Definition is DoodadDef { Type: DoodadType.Sign } sign)
                return sign;
        return null;
    }

    public const string Carrier = "!Carrier";
    public const string Flag = "!Flag";
    public const string UnderConstruction = "!(Under construction)";
    public const string ConstructionStopped = "!(Construction stopped)";

    /// <summary>
    /// The tip for the cursor cell <paramref name="cell"/>, the settler <paramref name="settler"/>, the building
    /// <paramref name="building"/> and the ship <paramref name="ship"/> the mouse ray hit (<see cref="EntityId.None"/> or null for
    /// none); <paramref name="drawn"/> says whether a building has a render instance; <paramref name="text"/> looks a key up in
    /// the text tables. The sources of <see cref="HoverTips.Registry"/> in the current scope, in order; none for none.
    /// </summary>
    [ReadsWorld]
    public static HoverTip For(IWorldView world, int local, MapPos cell, EntityId settler, EntityId building, Func<EntityId, bool> drawn,
                               Func<string, string> text, EntityId? ship = null)
    {
        var q = new HoverTipQuery(world, local, cell, settler, building, ship ?? EntityId.None, drawn, text);
        var sources = RegistrySet.Current.Get(HoverTips.Registry).Entries;
        for (int i = 0; i < sources.Count; i++)
            if (sources[i].Value(in q) is { } tip) return tip;
        return HoverTip.None;
    }

    /// <summary>
    /// <c>core.game.hover.settler</c>: the local player's settler under the mouse by its type (S 005ef740 step 1); a settler of
    /// another player is none, and so is no settler.
    /// </summary>
    [ReadsWorld]
    public static HoverTip? SettlerTip(in HoverTipQuery q)
    {
        if (!q.Settler.IsValid || !q.World.TryGet<ISettlerView>(q.Settler, out var s) || s.Owner != q.Local) return null;
        return s.SettlerType switch
        {
            SettlerType.Worker or SettlerType.Constructor or SettlerType.Specialist =>
                new HoverTip(q.Text((s.Profession?.Definition as GoodDef)?.Name ?? ""), false, EntityId.None),
            SettlerType.Carrier => new HoverTip(q.Text(Carrier), false, EntityId.None),
            // an own soldier gets the rich soldier tooltip (provider kind 3, TooltipSoldier::ShowFor S 00648070, <tipSoldier>,
            // description !Soldier, the settler's unique id as data; WorldTooltip)
            SettlerType.Soldier => new HoverTip("", false, q.Settler),
            _ => HoverTip.None,
        };
    }

    /// <summary>
    /// <c>core.game.hover.flag</c>: the local player's flag on the cursor cell (step 2). A cell outside the map ends the tests
    /// with no tip, as the original's cursor has no cell there.
    /// </summary>
    [ReadsWorld]
    public static HoverTip? FlagTip(in HoverTipQuery q)
    {
        if (q.World.Map is not { } map || !map.InMap(q.Cell)) return HoverTip.None;
        var flag = map.ObjectAt(q.Cell, EntityKind.Flag);
        return flag.IsValid && q.World.TryGet<IFlagView>(flag, out var f) && f.Owner == q.Local ? new HoverTip(q.Text(Flag), true, EntityId.None) : null;
    }

    /// <summary>
    /// <c>core.game.hover.building</c>: the building the ray hit, else the drawn one on or next to the cursor cell (step 3).
    /// </summary>
    [ReadsWorld]
    public static HoverTip? BuildingTip(in HoverTipQuery q)
    {
        var building = q.Building;
        if (!building.IsValid)
        {
            var at = SelectionRules.BuildingAtOrAdjacent(q.World, q.Cell);
            if (at.IsValid && q.Drawn(at)) building = at;
        }
        return building.IsValid && q.World.TryGet<IBuildingView>(building, out var b) && b.Type?.Definition is BuildingDef def
            ? new HoverTip(BuildingText(q.World, b, def, q.Text), true, EntityId.None) : null;
    }

    /// <summary>
    /// <c>core.game.hover.ship</c>: the ship the ray hit (step 4): the local player's names itself, any other blocks the sign.
    /// </summary>
    [ReadsWorld]
    public static HoverTip? ShipTip(in HoverTipQuery q)
    {
        if (!q.Ship.IsValid || !q.World.TryGet<IShipView>(q.Ship, out var hitShip)) return null;
        return hitShip.Owner == q.Local && q.World.View<INavyQueries>() is { } navy
            ? new HoverTip(q.Text(navy.ShipNameKey(q.Ship)), true, EntityId.None) : HoverTip.None;
    }

    /// <summary>
    /// <c>core.game.hover.sign</c>: the sign on the cursor cell (step 5).
    /// </summary>
    [ReadsWorld]
    public static HoverTip? SignTip(in HoverTipQuery q) =>
        SignAt(q.World, q.Cell) is { } sign ? new HoverTip(q.Text(sign.Name), false, EntityId.None) : null;

    /// <summary>
    /// A building's text: <c>"Ziegelei 100%"</c>, <c>"Ziegelei (Im Bau)"</c>, or the name alone (S 005ef740).
    /// </summary>
    [ReadsWorld]
    public static string BuildingText(IWorldView world, IBuildingView b, BuildingDef def, Func<string, string> text)
    {
        string name = text(def.Name);
        if (b.UnderConstruction) return $"{name} {text(b.Paused ? ConstructionStopped : UnderConstruction)}";
        if (!HasProductivity(def)) return name;
        // NLogic::Statistics::GetProductivity S 005373b0 (−1 without an entry), × 100, truncated (__ftol2), at least 0
        float productivity = world.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(b.Id, out var v) ? v : -1f;
        int percent = Math.Max(0, (int)(productivity * 100f));
        return $"{name} {percent}%";
    }

    /// <summary>
    /// <c>BuildingProperty::HasProductivity</c> S 005575e0: the productivity flag (<c>bp_setNoProductivity</c> clears it) and a
    /// planted deposit or a good in product slot 0.
    /// </summary>
    public static bool HasProductivity(BuildingDef def) =>
        def.Production.Productivity && (def.Production.PlantingDeposit?.Entry is not null || def.Production.Product.Good?.Entry is not null);
}

/// <summary>
/// What the mouse is over, as the interface asks it of the thread that holds the world (sim-boundary.md §4.4): the tooltip of
/// <see cref="HoverTipRules.For"/> for a cell, the settler under the mouse and what the mouse ray hit. Whether the building at
/// or beside the cell is drawn is the main thread's to know, so the answer carries both tips and the building they differ by.
/// </summary>
/// <param name="Local">the local player</param>
/// <param name="Cell">the cell under the mouse</param>
/// <param name="Settler">the settler whose sphere the mouse ray hits, none without one</param>
/// <param name="Hits">what the mouse ray hit (<see cref="WorldHits"/>)</param>
[ModApi(Since = "0.3")]
public sealed record HoverQuestion(int Local, MapPos Cell, EntityId Settler, WorldHits Hits) : IWorldQuery<HoverAnswer>
{
    /// <inheritdoc/>
    public HoverAnswer Answer(IWorldView live)
    {
        var drawn = HoverTipRules.For(live, Local, Cell, Settler, Hits.Building, static _ => true, Locale.Fetch, Hits.Ship);
        if (Hits.Building.IsValid) return new HoverAnswer(drawn, drawn, EntityId.None);
        var candidate = SelectionRules.BuildingAtOrAdjacent(live, Cell);
        if (!candidate.IsValid) return new HoverAnswer(drawn, drawn, EntityId.None);
        return new HoverAnswer(drawn, HoverTipRules.For(live, Local, Cell, Settler, Hits.Building, static _ => false, Locale.Fetch, Hits.Ship), candidate);
    }
}

/// <summary>
/// A <see cref="HoverQuestion"/>'s answer: the tip when the building at or beside the cell is drawn, the tip when it is not,
/// and that building (none when the two are the same tip).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct HoverAnswer(HoverTip IfDrawn, HoverTip IfNot, EntityId Candidate)
{
    /// <summary>
    /// The tip, by whether the candidate building is drawn.
    /// </summary>
    public HoverTip Pick(Func<EntityId, bool> drawn) => !Candidate.IsValid || drawn(Candidate) ? IfDrawn : IfNot;
}

/// <summary>
/// The pick test of the hover tooltip against the drawn characters (by their bounding sphere); the buildings, route buoys and
/// ships are <see cref="WorldPicks"/>'.
/// </summary>
public static class HoverPicks
{
    /// <summary>
    /// The part of a character's bounding sphere the ray must hit (<c>CCharacter::RayHitTest</c> S 00691220: radius × 0.8).
    /// </summary>
    public const float SphereShare = 0.8f;

    /// <summary>
    /// The pack animal's smaller sphere (<c>CCharacter::Init</c> S 00690760: a donkey carrier's radius × 0.66).
    /// </summary>
    public const float DonkeyShare = 0.66f;

    /// <summary>
    /// The bounding sphere of a mesh's points (<c>BoundingSphere::FromPointsStrided</c> S 0076b900): the centre is the mean of
    /// the points, the radius the largest distance from it.
    /// </summary>
    public static (Vector3 Centre, float Radius) Sphere(IReadOnlyList<System.Numerics.Vector3> points)
    {
        if (points.Count == 0) return (Vector3.Zero, 0);
        var sum = System.Numerics.Vector3.Zero;
        foreach (var p in points) sum += p;
        var c = sum * (1f / points.Count);
        float r2 = 0;
        foreach (var p in points) r2 = MathF.Max(r2, (p - c).LengthSquared());
        return (new Vector3(c.X, c.Y, c.Z), MathF.Sqrt(r2));
    }

    /// <summary>
    /// Whether a ray from <paramref name="origin"/> along the unit <paramref name="dir"/> meets a sphere ahead of it.
    /// </summary>
    public static bool RayHitsSphere(Vector3 origin, Vector3 dir, Vector3 centre, float radius)
    {
        var oc = origin - centre;
        float b = oc.Dot(dir), c = oc.Dot(oc) - radius * radius;
        float disc = b * b - c;
        return disc >= 0 && -b + MathF.Sqrt(disc) >= 0;
    }

    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<CharacterLook, StrongBox> spheres = new();

    sealed class StrongBox(Vector3 centre, float radius)
    {
        public readonly Vector3 Centre = centre;
        public readonly float Radius = radius;
    }

    /// <summary>
    /// <c>CCharacterMgr::PickCharacterByRay</c> S 00692fc0: the first drawn character, in the layer's order, whose sphere the
    /// ray hits: the sphere of its first mesh's bind pose (<c>CCharacter::Init</c> S 00690760), its centre offset from the
    /// character's position without turning or scaling, its radius × 0.8 × its class's share (a pack animal's 0.66). The
    /// figures whose class picks them by their sphere only (<see cref="CharacterPick.Sphere"/>: the base game's settlers and
    /// pack animals; the original's character manager holds no animals and no ships). The entity id, or none.
    /// </summary>
    public static EntityId Character(ICharacterPlaces layer, Vector3 origin, Vector3 dir)
    {
        foreach (var r in layer.Records)
        {
            if (!r.Drawn || r.Visual is not { Class.Pick: CharacterPick.Sphere } visual) continue;
            if (visual.Look.Levels.Length == 0) continue;
            var s = spheres.GetValue(visual.Look, look =>
            {
                var (c, radius) = Sphere(look.Levels[0].Positions);
                return new StrongBox(c, radius);
            });
            float radius = s.Radius * SphereShare * (float)visual.Class!.RadiusShare;
            if (RayHitsSphere(origin, dir, r.Transform.Origin + s.Centre, radius)) return new EntityId(r.Id);
        }
        return EntityId.None;
    }
}

/// <summary>
/// The world hover tooltip (<c>nMenu::Game::UpdateWorldHoverTooltip</c> S 005ef740 through
/// <c>UpdateHoverTooltipIfCellVisible</c> S 005efd60, called by <c>nMenu::Game::Update</c> S 005efea0): the HUD's tip, shown
/// at once (no hover time, <c>Tip::SetDescriptionAndShowNow</c> S 004b6030), at the cursor's top right and following it, fading
/// in and out over 0.2 s with the easing. Each frame, only while the mouse is over the world (no widget hovered: the original's
/// HUD root hover flag), no cinematic runs and the cursor cell is in the map and explored by the local player, the text is made
/// again (<see cref="HoverTipRules"/>). A text shows in the default popup (<see cref="UiTipPopup"/>); a new text closes the
/// popup and opens it again (its fade-in starts at 0, the popup being the same object, <c>nUi_FadeInObject</c> S 004c3d50); an
/// empty text closes it (<c>UiHoverTooltip_Cancel</c> S 004b5a20). An own soldier switches the tip to the soldier tip's
/// provider (<c>Tip::SetProvider</c> S 004b5960 closes what is shown) with the soldier's id as data and the description
/// <c>!Soldier</c>: the rich soldier tip (<see cref="SoldierTip"/>) opens, and stays as it is while the description does not
/// change (a second soldier hovered right after the first keeps the first one's tip, as in the original); anything else
/// switches back to the default popup. Any mouse button held closes it and keeps it closed; the cursor moving onto a widget
/// closes it (<c>Tip::Update</c> S 004b5a70).
/// </summary>
public sealed partial class WorldTooltip : Control
{
    /// <summary>
    /// The description of the soldier tip (S 005ef740).
    /// </summary>
    public const string SoldierDescription = "!Soldier";

    readonly Func<HoverTip?> probe = null!;
    readonly UiTipPopup popup = null!;
    Control? current;
    bool shown, soldierProvider;
    string description = "";
    EntityId data = EntityId.None;
    Vector2 lastMouse = new(float.NaN, float.NaN);

    public WorldTooltip() { }

    /// <param name="probe">the tip for this frame, or null when the original would not update it (the cell unexplored, a
    /// cinematic)</param>
    /// <param name="ui">the builder whose default popup shows the texts (<see cref="UiBuilder.TipLayout"/>)</param>
    public WorldTooltip(Func<HoverTip?> probe, UiBuilder? ui)
    {
        this.probe = probe;
        popup = new UiTipPopup(ui) { Visible = false };
        Name = "WorldTooltip";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        ZIndex = 100;
        AddChild(popup);
    }

    /// <summary>
    /// The text shown in the default popup, or the description of the rich tip shown; empty when closed.
    /// </summary>
    public string Shown => shown ? description : "";

    /// <summary>
    /// The popup shown (the default popup or the soldier tip), null when closed.
    /// </summary>
    public Control? Popup => shown ? current : null;

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        var viewport = GetViewport();
        var mouse = viewport.GetMousePosition();
        bool moved = mouse != lastMouse;
        lastMouse = mouse;
        bool down = Input.IsMouseButtonPressed(MouseButton.Left) || Input.IsMouseButtonPressed(MouseButton.Right)
            || Input.IsMouseButtonPressed(MouseButton.Middle);
        if (shown && down) Close();
        if (viewport.GuiGetHoveredControl() is not null)
        {
            if (shown && moved) Close();
        }
        else if (IsVisibleInTree())
        {
            using (BuildMode.UiFrameProfile.Time("hoverTooltip"))
                if (probe() is { } tip)
                {
                    Update(tip, down, mouse);
                    // the end of S 005ef740: cursor 2 over an own object, else 0 (Cursor::SelectCursor S 00492960; the shipped
                    // cursors 0 and 2 are the same picture)
                    UiCursors.Select(tip.OwnObject ? UiCursors.OwnObject : UiCursors.Main);
                }
        }
        // the HUD root hidden: cursor 0 (the start of S 005ef740) [inferred: the tooltip's visibility is the HUD root's]. Over a
        // widget the cursor is left as it is [inferred: the original's world pick runs below its widgets' test, not read]
        else UiCursors.Select(UiCursors.Main);
        if (shown && current is { } p) p.Position = UiTips.Place(mouse, p.Size, viewport.GetVisibleRect().Size, UiTipAlign.TopRight).Floor();
    }

    // the end of UpdateWorldHoverTooltip S 005ef740: the provider, the data and the description
    void Update(HoverTip tip, bool down, Vector2 mouse)
    {
        if (tip.Soldier.IsValid)
        {
            if (!soldierProvider)
            {
                Close();
                soldierProvider = true;
            }
            data = tip.Soldier;
            ShowNow(Locale.Fetch(SoldierDescription), down, mouse);
            return;
        }
        if (soldierProvider)
        {
            data = EntityId.None;
            Close();
            soldierProvider = false;
        }
        if (tip.Text.Length > 0) ShowNow(tip.Text, down, mouse);
        else Close();
    }

    // [known] Tip::SetDescriptionAndShowNow S 004b6030: a new description (SetDescription S 004b5c50 is true only on a changed
    // text), or none shown, closes what is shown and (no mouse button held) opens the provider's popup with the eased fade from 0;
    // the same text keeps the shown tip. Its shown state (2) is separate from Tip::Update's state 1
    void ShowNow(string text, bool down, Vector2 mouse)
    {
        bool changed = text != description;
        description = text;
        if (!changed && shown) return;
        Close();
        if (down) return;
        var p = soldierProvider ? UiTips.Make(RichTipKinds.Soldier, this, data) : popup;
        if (p is null) return;
        if (p == popup) popup.SetText(text);
        else
        {
            p.MouseFilter = MouseFilterEnum.Ignore;
            AddChild(p);
        }
        current = p;
        shown = true;
        UiTips.ClearAnimations(p);
        UiTips.FadeIn(p);
        GD.Print($"core.game.tip: \"{text}\" at {mouse}");
    }

    void Close()
    {
        if (!shown || current is not { } p) return;
        shown = false;
        current = null;
        UiTips.ClearAnimations(p);
        UiTips.FadeOut(p, eased: true, done: p == popup ? null : () =>
        {
            if (IsInstanceValid(p)) p.QueueFree();
        });
    }
}

/// <summary>
/// What a hover tip's source is asked (<see cref="HoverTipSource"/>), on the thread that holds the world: the cursor cell, what
/// the mouse ray hit and how the tip's texts are looked up.
/// </summary>
/// <param name="World">the live world</param>
/// <param name="Local">the local player</param>
/// <param name="Cell">the cell under the mouse</param>
/// <param name="Settler">the settler whose sphere the mouse ray hits, none without one</param>
/// <param name="Building">the building the mouse ray hits, none without one</param>
/// <param name="Ship">the ship the mouse ray hits, none without one</param>
/// <param name="Drawn">whether a building has a render instance (the question asks once as if it had, once as if not)</param>
/// <param name="Text">looks a text key up in the text tables</param>
[ModApi(Since = "0.4")]
public readonly record struct HoverTipQuery(IWorldView World, int Local, MapPos Cell, EntityId Settler, EntityId Building, EntityId Ship,
                                            Func<EntityId, bool> Drawn, Func<string, string> Text);

/// <summary>
/// A source of the world hover tooltip, an entry of <see cref="HoverTips.Registry"/>: the tip when the thing it knows is under
/// the mouse (<see cref="HoverTip.None"/> to show no tip and end the tests), null to leave it to the next source.
/// </summary>
[ModApi(Since = "0.4")]
public delegate HoverTip? HoverTipSource(in HoverTipQuery query);

/// <summary>
/// The sources of the world hover tooltip in their order (docs/remake/mods.md §14.5; <see cref="HoverTipRules"/>): core.game
/// registers the original's five tests (<see cref="Register"/>, orders 100 to 500); a mod puts its own source between them, or
/// replaces or wraps one by name:
/// <code><![CDATA[
/// ctx.Register(HoverTips.Registry, "mymod.hover.well", (in HoverTipQuery q) => IsWell(q.World, q.Cell)
///     ? new HoverTip(q.Text("!mymod.well"), false, EntityId.None) : null, before: HoverTips.Flag);
/// ]]></code>
/// Asked on the thread that holds the world (<see cref="HoverQuestion"/>), so a source reads the live world and touches nothing
/// of Godot.
/// </summary>
[ModApi(Since = "0.4")]
public static class HoverTips
{
    /// <summary>
    /// The sources by name, lower order asked first.
    /// </summary>
    public static readonly RegistryKey<HoverTipSource> Registry = new("core.game.hoverTips");

    /// <summary>
    /// The names of the base game's sources (S 005ef740's tests in order).
    /// </summary>
    public const string Settler = "core.game.hover.settler", Flag = "core.game.hover.flag", Building = "core.game.hover.building",
        Ship = "core.game.hover.ship", Sign = "core.game.hover.sign";

    /// <summary>
    /// Registers the base game's sources for <paramref name="to"/> (core.game's client entry point; a test or a tool without a
    /// client mod set for an owner of its choice).
    /// </summary>
    public static void Register(Registrar to)
    {
        to.Register<HoverTipSource>(Registry, Settler, HoverTipRules.SettlerTip, 100);
        to.Register<HoverTipSource>(Registry, Flag, HoverTipRules.FlagTip, 200);
        to.Register<HoverTipSource>(Registry, Building, HoverTipRules.BuildingTip, 300);
        to.Register<HoverTipSource>(Registry, Ship, HoverTipRules.ShipTip, 400);
        to.Register<HoverTipSource>(Registry, Sign, HoverTipRules.SignTip, 500);
    }
}
