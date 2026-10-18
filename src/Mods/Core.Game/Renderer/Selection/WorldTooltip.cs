using Godot;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Characters;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the world tooltip says for the thing under the mouse: its text (localised; empty for none), whether it is an own
/// object (the original then selects mouse cursor 2, the same picture as cursor 0 in the shipped <c>cursors.xml</c>), and an
/// own soldier, for which the original shows the rich soldier tooltip instead.
/// </summary>
public readonly record struct HoverTip(string Text, bool OwnObject, EntityId Soldier)
{
    public static HoverTip None => new("", false, EntityId.None);
}

/// <summary>
/// The texts of the world hover tooltip (<c>nMenu::Game::UpdateWorldHoverTooltip</c> S 005ef740, read in the binary; ingame-ui.md
/// §3.4), the first that applies:
/// <list type="number">
/// <item><description>the local player's settler under the mouse (<c>Cursor_PickRayAtMousePixel</c> S 00787980, a foreign one
/// counts as none): a worker, builder or specialist shows its profession's name, a carrier <c>!Carrier</c>, a soldier the
/// soldier tooltip (<see cref="HoverTip.Soldier"/>), any other type nothing; nothing further is tested;</description></item>
/// <item><description>a flag of the local player on the cursor cell (<c>NNet::System::FindFlagAt</c>): <c>!Flag</c>;</description></item>
/// <item><description>a building under the mouse (<c>PickVisibleEntityAtMouse</c> S 00787cc0), else one on or next to the
/// cursor cell that has a render instance (<c>PickSelectableEntityAtCell</c> S 00787f40), of any owner: its name, then a space
/// and <c>!(Construction stopped)</c> or <c>!(Under construction)</c> while it is a site (paused or not), else, when its type
/// has a productivity (<c>BuildingProperty::HasProductivity</c> S 005575e0: the flag set and the type plants or makes a good
/// in slot 0), a space, the productivity in percent truncated and at least 0, and <c>%</c>;</description></item>
/// <item><description>an own ship under the mouse: its name [not built: the remake picks no ships yet];</description></item>
/// <item><description>a sign on the cursor cell (<c>NDoodads::System::FindDoodadAtCell(cell, 1)</c> S 00543dc0: a temporary
/// doodad of type 1 on the cell's sample vertex): its name.</description></item>
/// </list>
/// Names go through the text tables (<c>Localization::GetText</c> S 00496070); the building's text is put together from
/// translated parts, as the original's stream does.
/// </summary>
public static class HoverTipRules
{
    public const string Carrier = "!Carrier";
    public const string Flag = "!Flag";
    public const string UnderConstruction = "!(Under construction)";
    public const string ConstructionStopped = "!(Construction stopped)";

    /// <summary>
    /// The tip for the cursor cell <paramref name="cell"/>, the settler <paramref name="settler"/> and the building
    /// <paramref name="building"/> the mouse ray hit (<see cref="EntityId.None"/> for none); <paramref name="drawn"/> says
    /// whether a building has a render instance; <paramref name="text"/> looks a key up in the text tables.
    /// </summary>
    public static HoverTip For(IWorldView world, int local, MapPos cell, EntityId settler, EntityId building, Func<EntityId, bool> drawn,
                               Func<string, string> text)
    {
        if (settler.IsValid && world.TryGet<ISettlerView>(settler, out var s) && s.Owner == local)
            return s.SettlerType switch
            {
                SettlerType.Worker or SettlerType.Constructor or SettlerType.Specialist =>
                    new HoverTip(text((s.Profession?.Definition as GoodDef)?.Name ?? ""), false, EntityId.None),
                SettlerType.Carrier => new HoverTip(text(Carrier), false, EntityId.None),
                // an own soldier gets the rich soldier tooltip (provider kind 3, TooltipSoldier::ShowFor S 00648070, <tipSoldier>,
                // description !Soldier, the settler's unique id as data; WorldTooltip)
                SettlerType.Soldier => new HoverTip("", false, settler),
                _ => HoverTip.None,
            };
        if (world.Map is not { } map || !map.InMap(cell)) return HoverTip.None;
        var flag = map.ObjectAt(cell, CellLayer.Flag);
        if (flag.IsValid && world.TryGet<IFlagView>(flag, out var f) && f.Owner == local) return new HoverTip(text(Flag), true, EntityId.None);
        if (!building.IsValid)
        {
            var at = SelectionRules.BuildingAtOrAdjacent(world, cell);
            if (at.IsValid && drawn(at)) building = at;
        }
        if (building.IsValid && world.TryGet<IBuildingView>(building, out var b) && b.Type?.Definition is BuildingDef def)
            return new HoverTip(BuildingText(world, b, def, text), true, EntityId.None);
        // [TODO] S 005ef740: the own ship under the mouse (nGame::Cursor::PickShipAtMouse S 00787a30) names itself
        // (NNavy::Ship::GetNameKey S 005bb8b0, own object) before the sign; the remake picks no ships yet
        if (world.View<DoodadSystem>()?.FindAtCell(cell, DoodadType.Sign)?.Definition is { } sign)
            return new HoverTip(text(sign.Name), false, EntityId.None);
        return HoverTip.None;
    }

    /// <summary>
    /// A building's text: <c>"Ziegelei 100%"</c>, <c>"Ziegelei (Im Bau)"</c>, or the name alone (S 005ef740).
    /// </summary>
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
/// The pick tests of the hover tooltip against what is drawn: characters by their bounding sphere, buildings by their box.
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

    /// <summary>
    /// Whether a ray from <paramref name="origin"/> along <paramref name="dir"/> meets a box ahead of it (the slab test).
    /// </summary>
    public static bool RayHitsBox(Vector3 origin, Vector3 dir, Aabb box)
    {
        float near = float.NegativeInfinity, far = float.PositiveInfinity;
        for (int axis = 0; axis < 3; axis++)
        {
            float o = origin[axis], d = dir[axis], lo = box.Position[axis], hi = box.End[axis];
            if (MathF.Abs(d) < 1e-12f)
            {
                if (o < lo || o > hi) return false;
                continue;
            }
            float t0 = (lo - o) / d, t1 = (hi - o) / d;
            if (t0 > t1) (t0, t1) = (t1, t0);
            near = MathF.Max(near, t0);
            far = MathF.Min(far, t1);
            if (near > far) return false;
        }
        return far >= 0;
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
    /// character's position without turning or scaling, its radius × 0.8 (a pack animal's × 0.66 more). Settlers and pack
    /// animals only (the original's character manager holds no animals and no ships). The entity id, or none.
    /// </summary>
    public static EntityId Character(CharacterLayer layer, Vector3 origin, Vector3 dir)
    {
        foreach (var r in layer.Records)
        {
            if (!r.Drawn || r.Visual is not { } visual || r.Spec.Family is not (CharacterFamily.Settler or CharacterFamily.Ox)) continue;
            if (visual.Look.Levels.Length == 0) continue;
            var s = spheres.GetValue(visual.Look, look =>
            {
                var (c, radius) = Sphere(look.Levels[0].Positions);
                return new StrongBox(c, radius);
            });
            float radius = s.Radius * SphereShare * (r.Spec.Family == CharacterFamily.Ox ? DonkeyShare : 1f);
            if (RayHitsSphere(origin, dir, r.Transform.Origin + s.Centre, radius)) return new EntityId(r.Id);
        }
        return EntityId.None;
    }

    /// <summary>
    /// <c>PickVisibleEntityAtMouse</c> S 00787cc0 over <c>Pick_MapObjectAtScreenPos</c> S 0068c920: the first building, in the
    /// layer's order, whose box the ray meets, kept only when its anchor cell is explored by its owner
    /// (<c>NMap::Exploration::IsExplored</c> S 00542b10 with the building's owner, not the local player). The original walks the
    /// map objects of kinds 6 (building) and 8 (ship route), tests the box and then the model, stops at the first hit, and
    /// keeps it only when it is of kind 6 and its vslot +4 returns 0; the remake tests the buildings' boxes alone (the TODO
    /// below).
    /// </summary>
    public static EntityId Building(BuildingLayer layer, IWorldView world, Vector3 origin, Vector3 dir)
    {
        // [TODO] S 0068c920 / S 00787cc0: the original walks the map objects of kinds 6 (building) and 8 (ship route) in the
        // object renderer's order, tests the box then the model (vslot +0x24), stops at the first hit, and the caller keeps it
        // only when it is kind 6 and its vslot +4 returns 0; here only the buildings' boxes are tested (no model ray test, no
        // ship-route markers as occluders, no vslot +4 check, whose meaning is still to be read from the kind-6 object's
        // vtable)
        foreach (var node in layer.Nodes)
        {
            if (layer.WorldBounds(node.Entity) is not { } box || !RayHitsBox(origin, dir, box)) continue;
            var id = new EntityId(node.Entity);
            if (world.TryGet<IBuildingView>(id, out var b) && world.Map is { } map && map.InMap(b.Cell) && b.Owner >= 0 && !map.IsExplored(b.Cell, b.Owner))
                return EntityId.None;
            return id;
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
    readonly UiTipPopup popup = new() { Visible = false };
    Control? current;
    bool shown, soldierProvider;
    string description = "";
    EntityId data = EntityId.None;
    Vector2 lastMouse = new(float.NaN, float.NaN);

    public WorldTooltip() { }

    /// <param name="probe">the tip for this frame, or null when the original would not update it (the cell unexplored, a
    /// cinematic)</param>
    public WorldTooltip(Func<HoverTip?> probe)
    {
        this.probe = probe;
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
        // [TODO] S 005ef740: the mouse cursor's picture (nUi::Cursor::SelectCursor S 00492960: 2 over an own object, else 0, and
        // 0 while the HUD root is hidden) is not selected; the shipped cursors 0 and 2 are the same picture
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
        else if (IsVisibleInTree() && probe() is { } tip) Update(tip, down, mouse);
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
