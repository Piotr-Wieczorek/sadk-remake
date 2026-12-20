using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Session;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// The info maps 2 and 3: the original's overlay panel (<c>nMenu::OverlayPanel</c>, <c>menuingame.xml &lt;overlayPanel&gt;</c>;
/// ingame-ui.md §3.8.6, hud-panels.md §3.6.1) with its building, soldier and fight overlays (<see cref="BuildingOverlayView"/>,
/// <see cref="SoldierOverlayView"/>, <see cref="FightOverlayView"/>).
/// <para>
/// Layers (<c>OverlayPanel::SetLayerEnabled</c> S 0061fa40): five switches; 2, 3 and 4 are on from the start
/// (<c>LoadFromXml</c> S 0061fc60), 0 and 1 are toggled by <c>btInfoMap2</c> (hotkey <c>e</c>) and <c>btInfoMap3</c>
/// (<c>m</c>) (<c>nMenu::Game::OnButtonClick</c> S 005eb850, <c>ToggleLayer</c> S 0061faf0). An overlay shows while its anchor
/// projects onto the screen, its own test passes and its category's layer is on, fading in or out over 0.2 s
/// (<c>Overlay::SetWorldPosition</c> S 0063d870); it is placed with its centre on the anchor, lifted by a fraction of the
/// screen height, and never scaled. Overlays are drawn in the order they were made. The panel's <c>alphaPlane</c> has no shape
/// in the layout and draws nothing; it is not built.
/// </para>
/// <para>
/// Building overlays (<c>CreateBuildingOverlay</c> S 0061f980, from the building-created callback S 005ead80) exist for the
/// local human player's buildings only, category 1 for the military types (<see cref="InfoMapRules.BuildingCategory"/>), else
/// 0; the anchor is the building's cell on the terrain (<c>SetWorldCellWithSizeOffset</c> S 0063e770), lifted by its size
/// (<see cref="InfoMapRules.Lift"/>). The content is refreshed every frame while the overlay shows
/// (<c>UpdateFromBuilding</c> S 006403c0, <see cref="InfoMapRules.Building"/>).
/// </para>
/// <para>
/// Soldier overlays (<c>CreateSoldierOverlay</c> S 0061f770) exist for every player's soldiers while they are in a fight:
/// made on "entered fight" (callback slot 10, <c>Game::OnSoldierEnteredFight</c> S 005eae00; <see cref="SoldierFightLinkChanged"/>),
/// destroyed on "left fight" (slot 11); category 1. Each frame the anchor is the top of the soldier's character
/// (<c>UpdatePositionFromSettler</c> S 0064ba40, <see cref="Characters.CharacterLayer.TryTop"/>); a character not drawn fades
/// the overlay out. The health and colour are refreshed at creation and every frame while it shows.
/// </para>
/// <para>
/// Fight overlays (<c>CreateFightOverlay</c> S 0061f830, made and destroyed by <c>OnFightAdded</c> S 005eade0, slots 13 and 14)
/// exist for every fight, category 4 and so always on. The anchor is the fight's target cell (<c>+0x48</c>) on the terrain
/// (<c>SetWorldCell</c> S 0063da50), lifted by the target type's size with the template's own offsets
/// (<c>OverlayFight::UpdateWorldPosition</c> S 0063e310); without a cell or a target the overlay is hidden at once.
/// </para>
/// </summary>
public sealed partial class InfoOverlayPanel : Control
{
    /// <summary>
    /// The icon set of the missing goods (<c>iconconfig.xml &lt;SmallRedGoods&gt;</c>, IconConfig <c>smallRedGoodIcons</c>).
    /// </summary>
    public const string SmallRedGoods = "SmallRedGoods";

    /// <summary>
    /// The player colours of <c>iconconfig.xml</c> (<see cref="InfoMapRules.PlayerColours"/>).
    /// </summary>
    public const string PlayerColors = "PlayerColors";

    /// <summary>
    /// The templates of the soldier and fight overlays in <c>templates.xml</c> (<c>OverlaySoldier::InitAndAttachToParent</c>
    /// S 0063e030, <c>OverlayFight::InitAndAttachToParent</c> S 0063e3b0).
    /// </summary>
    public const string SoldierTemplate = "overlaySoldier", FightTemplate = "overlayFight";

    readonly UiBuilder ui = null!;
    readonly BuildingOverlayLayout layout = null!;
    readonly UiElement soldierTemplate = null!, fightTemplate = null!;
    readonly (float Small, float Medium, float Large) fightLift;
    readonly IReadOnlyList<Color> playerColours = InfoMapRules.ImagePlayerColours;
    readonly Func<IWorldView> world = null!;
    readonly Func<ISimHost?> host = static () => null;

    // the looks of the world's placement classes (the lift by a type's classes), the base game's without a world
    BuildMode.PlotLookSet Looks => BuildMode.PlotLooks.OfHost(host());
    // the overlays' question of the world, one for the whole match, and the overlays it names now
    readonly OverlayQuestion question = new(-1);
    readonly WatchedAnswer<OverlayQuestion, OverlayContent> watched = new();
    readonly List<EntityId> wantBuildings = new(), wantSoldiers = new(), wantFights = new();
    // the question a Sync asks (answered at once while the match is set up)
    readonly Questions questions = null!;
    readonly MapGeometry geometry = null!;
    readonly Func<EntityId, Vector3?>? characterTop;
    readonly int local;
    readonly Dictionary<string, Texture2D?> goodIcons = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, UiPicture> goodPictures = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<EntityId, Entry> overlays = new();
    readonly bool[] layers = InfoMapRules.StartLayers();

    /// <summary>
    /// What an overlay belongs to.
    /// </summary>
    public enum OverlayKind { Building, Soldier, Fight }

    sealed class Entry
    {
        public Control View = null!;
        public OverlayKind Kind;
        public int Category;
        public Vector3 Anchor;
        public float Lift;
        public float Alpha;
        // a fight's place is the world's to say: false until its first answer (the overlay stays hidden)
        public bool Placed;
        // the running fade's target opacity (1 in, 0 out), null when idle (the overlay's owned animations)
        public float? Fade;
    }

    // a building's missing goods' pictures, kept for the next building
    readonly List<Texture2D?> missing = new();

    public InfoOverlayPanel() { }

    /// <param name="ui">builds the overlays from <c>templates.xml</c></param>
    /// <param name="templates">the document <c>templates.xml</c></param>
    /// <param name="icons">the match's <c>iconconfig.xml</c> (the missing goods' icons, the empty good, the player colours)</param>
    /// <param name="world">the world whose views are read</param>
    /// <param name="geometry">the shown map's geometry</param>
    /// <param name="local">the local player</param>
    /// <param name="characterTop">the top of an entity's character this frame, null when it is not drawn
    /// (<see cref="Characters.CharacterLayer.TryTop"/>); without it soldier overlays never show</param>
    /// <param name="palette">the players' colours, whose interface colours tint the soldiers' overlays (null: the original's eight of
    /// <c>iconconfig.xml</c>)</param>
    /// <param name="host">the host the overlays' question is asked of (<see cref="OverlayQuestion"/>); null or a null host
    /// answers it at once from <paramref name="world"/></param>
    public InfoOverlayPanel(UiBuilder ui, XDocument? templates, Panels.IconConfig icons, Func<IWorldView> world, MapGeometry geometry, int local,
                            Func<EntityId, Vector3?>? characterTop = null, PlayerPalette? palette = null, Func<ISimHost?>? host = null)
    {
        this.ui = ui;
        this.world = world;
        if (host is not null) this.host = host;
        question = new OverlayQuestion(local);
        questions = new Questions(this.host, world);
        this.geometry = geometry;
        this.local = local;
        this.characterTop = characterTop;
        ui.Kinds.TryAdd("clocksymbol", () => new UiClockSymbol());
        layout = new BuildingOverlayLayout(ui.Templates, templates);
        var root = templates?.Root;
        soldierTemplate = ui.Templates.Element(root?.Element(SoldierTemplate) ?? new XElement(SoldierTemplate));
        fightTemplate = ui.Templates.Element(root?.Element(FightTemplate) ?? new XElement(FightTemplate));
        // the constructor's lift (S 0063e110: large 0.09, medium 0.06, small 0.04), then the template's (LoadFromXml S 0063e450)
        var d = InfoMapRules.DefaultLift;
        fightLift = (fightTemplate.Float("offsetSmall", d.Small), fightTemplate.Float("offsetMedium", d.Medium), fightTemplate.Float("offsetLarge", d.Large));
        playerColours = palette?.Interface ?? InfoMapRules.PlayerColours(icons.Document?.Root?.Element(PlayerColors));
        Name = "OverlayPanel";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        // looked up without regard to case (the remake's; the original's FindChild S 006e7980 compares the bytes)
        foreach (var (name, picture) in icons.SmallRedGoods) goodPictures.TryAdd(name, picture);
        // a good without a small red icon shows IconConfig's empty good (S 0063fd10; iconconfig.xml <Goods><EmptyGood>)
        emptyGood = icons.Goods.Of(Selection.GoodIcons.EmptyGood);
    }

    readonly UiPicture? emptyGood;
    Texture2D? emptyGoodTexture;

    /// <summary>
    /// A layer is on.
    /// </summary>
    public bool Layer(int index) => index >= 0 && index < layers.Length && layers[index];

    /// <summary>
    /// <c>ToggleLayer</c> S 0061faf0: <c>btInfoMap2</c> toggles layer 0 (productivity), <c>btInfoMap3</c> layer 1 (military).
    /// </summary>
    public void ToggleLayer(int index)
    {
        if (index < 0 || index >= layers.Length) return;
        layers[index] = !layers[index];
    }

    /// <summary>
    /// The overlays of a kind.
    /// </summary>
    public int CountOf(OverlayKind kind) => overlays.Values.Count(o => o.Kind == kind);

    /// <summary>
    /// The building overlays.
    /// </summary>
    public int Count => CountOf(OverlayKind.Building);

    /// <summary>
    /// The overlays shown now (fully or fading): the entity each belongs to, its kind and its view.
    /// </summary>
    public IEnumerable<(EntityId Entity, OverlayKind Kind, Control View)> Shown =>
        overlays.Where(o => o.Value.View.Visible).Select(o => (o.Key, o.Value.Kind, o.Value.View));

    /// <summary>
    /// The world's events: the local player's buildings get an overlay (S 0061f980) and lose it when removed (S 005eadb0); a
    /// soldier gets one when it enters a fight and loses it when it leaves (slots 10 and 11); a fight gets one when it is
    /// added and loses it when removed (slots 13 and 14). A settler that goes loses its overlay as well [the remake's own
    /// guard: the original's soldier leaves its fight before it is deleted].
    /// </summary>
    public void Apply(SimEvent e)
    {
        switch (e)
        {
            case BuildingAdded a when a.Owner == local:
                AddBuilding(a.Id, a.Type?.Definition as BuildingDef, a.Cell);
                break;
            case SoldierFightLinkChanged l:
                if (l.Entered) AddSoldier(l.Soldier);
                else Remove(l.Soldier);
                break;
            case EntityAdded a when a.Kind == EntityKind.Fight:
                AddFight(a.Id);
                break;
            case EntityRemoved r when r.Kind == EntityKind.Building || r.Kind == EntityKind.Fight || r.Kind == EntityKind.Settler:
                Remove(r.Id);
                break;
        }
    }

    /// <summary>
    /// Takes what the world holds now (the match's start, a loaded game): the local player's buildings, the fights with a
    /// target cell and the soldiers in a fight, in that order.
    /// </summary>
    public void Sync()
    {
        questions.Ask(new OverlaySeedQuery(local), seed =>
        {
            foreach (var (id, type, cell) in seed.Buildings) AddBuilding(id, type.Definition as BuildingDef, cell);
            foreach (var id in seed.Fights) AddFight(id);
            foreach (var id in seed.Soldiers) AddSoldier(id);
        });
    }

    // CreateBuildingOverlay S 0061f980: made at the building's cell; the original fills it once at creation
    // (UpdateFromBuilding), here its content comes with the first answer after it shows (it fades in from nothing)
    void AddBuilding(EntityId id, BuildingDef? def, MapPos cell)
    {
        if (overlays.ContainsKey(id) || def is null) return;
        var view = new BuildingOverlayView(ui, layout) { Visible = false };
        AddChild(view);
        overlays[id] = new Entry
        {
            View = view, Kind = OverlayKind.Building, Category = InfoMapRules.BuildingCategory(def), Anchor = CellPoint(cell),
            Lift = InfoMapRules.Lift(def.Size, layout.Lift.Small, layout.Lift.Medium, layout.Lift.Large, Looks),
        };
    }

    // CreateSoldierOverlay S 0061f770: made, category 1 (its health and colour come with the first answer after it shows)
    void AddSoldier(EntityId id)
    {
        if (overlays.ContainsKey(id)) return;
        var view = new SoldierOverlayView(ui, soldierTemplate) { Visible = false };
        AddChild(view);
        overlays[id] = new Entry { View = view, Kind = OverlayKind.Soldier, Category = InfoMapRules.Military };
    }

    // CreateFightOverlay S 0061f830: made, category 4 (its place and display come with the first answer)
    void AddFight(EntityId id)
    {
        if (overlays.ContainsKey(id)) return;
        var view = new FightOverlayView(ui, fightTemplate) { Visible = false };
        AddChild(view);
        overlays[id] = new Entry { View = view, Kind = OverlayKind.Fight, Category = InfoMapRules.Fights };
    }

    void Remove(EntityId id)
    {
        if (!overlays.Remove(id, out var e)) return;
        e.View.QueueFree();
    }

    // SetWorldCell S 0063da50 → TerrainGrid::CellToWorldPos S 00687790: the cell's vertex on the terrain
    Vector3 CellPoint(MapPos cell)
    {
        var p = geometry.CellCenter(cell);
        p.Y = geometry.HeightAt(p.X, p.Z);
        return p;
    }

    public override void _Process(double delta)
    {
        using var timedFrame = Sadk.Presentation.Simulation.FrameProfile.Time(this, "_Process");
        questions.Take();
        if (overlays.Count == 0 || GetViewport().GetCamera3D() is not { } camera) return;
        var viewport = GetViewportRect().Size;
        // the overlays' content as their question answers it for this frame (null until the first answer)
        var content = watched.TryAnswer(host(), world(), question, out var answered) ? answered : null;
        wantBuildings.Clear();
        wantSoldiers.Clear();
        wantFights.Clear();
        foreach (var (id, e) in overlays)
        {
            switch (e.Kind)
            {
                case OverlayKind.Soldier:
                    // UpdatePositionFromSettler S 0064ba40: without a character the overlay is hidden at once; else its top, and
                    // the character's visible byte is the overlay's test (the remake's characters are always shown)
                    if (characterTop?.Invoke(id) is not { } top)
                    {
                        Hide(e);
                        Advance(e, delta);
                        continue;
                    }
                    e.Anchor = top;
                    break;
                case OverlayKind.Fight:
                    // every fight's place is asked for; a fight the answer does not know yet keeps its place
                    wantFights.Add(id);
                    if (content is not null && content.Fights.TryGetValue(id, out var f))
                    {
                        e.Placed = f.Shown;
                        if (f.Shown)
                        {
                            e.Anchor = CellPoint(f.Cell);
                            e.Lift = f.TargetSize >= 0 ? InfoMapRules.Lift(f.TargetSize, fightLift.Small, fightLift.Medium, fightLift.Large, Looks) : 0f;
                        }
                    }
                    // UpdateWorldPosition S 0063e310: no cell or no target hides it at once
                    if (!e.Placed)
                    {
                        Hide(e);
                        Advance(e, delta);
                        continue;
                    }
                    break;
            }
            var p = camera.UnprojectPosition(e.Anchor);
            bool show = layers[e.Category] && InfoMapRules.OnScreen(p, viewport, !camera.IsPositionBehind(e.Anchor));
            // [known] Overlay::SetWorldPosition S 0063d870 (disassembly 0063d9b2..0063da40): placed every frame, centred on its anchor; a
            // hidden overlay with no fade running ([+0x13c] == 0) and an enabled layer (OverlayPanel::IsLayerEnabled S 0061fae0)
            // fades in from 0
            // (FadeIn → nUi_FadeInObject S 004c3d50), a shown one with no fade running fades out, 0.2 s, linear; a running fade
            // finishes first. The fade advances after the placement (nUi::Object::Update)
            e.View.Position = InfoMapRules.Corner(p, e.View.Size, e.Lift, viewport.Y);
            if (e.Fade is null)
            {
                if (show && !e.View.Visible)
                {
                    e.Alpha = 0;
                    e.Fade = 1;
                    e.View.Visible = true;
                }
                else if (!show && e.View.Visible) e.Fade = 0;
            }
            Advance(e, delta);
            // the content is refreshed in every frame while the overlay shows (S 00641030, S 0063de50, S 0063e2d0), from the
            // answer of the overlays' question; the views apply only what changed. An overlay that shows is asked for, so its
            // content comes with the next answer
            if (!e.View.Visible) continue;
            switch (e.View)
            {
                case BuildingOverlayView b:
                    wantBuildings.Add(id);
                    if (content is not null && content.Buildings.TryGetValue(id, out var shown)) Refresh(content, shown, b);
                    break;
                case SoldierOverlayView sv:
                    wantSoldiers.Add(id);
                    // OverlaySoldier::UpdateHealthAndColor S 0063dd30: the original indexes its colour table without a check; an
                    // index outside it keeps the dot's colour [the remake's own guard]
                    if (content is not null && content.Soldiers.TryGetValue(id, out var soldier))
                        sv.Apply(soldier.Health, soldier.Colour >= 0 && soldier.Colour < playerColours.Count ? playerColours[soldier.Colour] : null);
                    break;
                case FightOverlayView fv:
                    // OverlayFight::UpdateDisplay S 0063e190: the target's name, the swords, the clock
                    if (content is not null && content.Fights.TryGetValue(id, out var fight)) fv.Apply(fight.TargetName, fight.Clock);
                    break;
            }
        }
        Want();
    }

    public override void _ExitTree() => watched.Dispose();

    // the overlays asked for from now on: a new object only when they are not the ones asked for already
    void Want()
    {
        var now = question.Wanted;
        if (Same(now.Buildings, wantBuildings) && Same(now.Soldiers, wantSoldiers) && Same(now.Fights, wantFights)) return;
        question.Wanted = new OverlayWanted(wantBuildings.ToArray(), wantSoldiers.ToArray(), wantFights.ToArray());
    }

    static bool Same(EntityId[] asked, List<EntityId> wanted)
    {
        if (asked.Length != wanted.Count) return false;
        for (int i = 0; i < asked.Length; i++)
            if (asked[i] != wanted[i]) return false;
        return true;
    }

    // the overlay's Hide [known] (vtbl +0x28 of the overlay vtables 007f68bc, 007f6a1c, 007f6b44, 007f6cc4 =
    // nUi::Object::Hide S 004a1130, which never touches the owned animations +0x134/+0x13c): hidden at once; a running fade
    // goes on (on the hidden overlay) and keeps a new one from starting until it ends (SetWorldPosition S 0063d870 tests the
    // owned animations' count)
    static void Hide(Entry e) => e.View.Visible = false;

    // the running fade's step (AnimationAlphaFade::Update S 004d2220, linear: the overlays fade without easing)
    static void Advance(Entry e, double delta)
    {
        if (e.Fade is { } to)
        {
            e.Alpha = Mathf.MoveToward(e.Alpha, to, (float)delta / InfoMapRules.FadeSeconds);
            if (e.Alpha == to)
            {
                e.Fade = null;
                // [known] the fade-out (nUi_FadeOutObject S 004c3c30: from 1 to 0) ends with the overlay hidden: AnimationAlphaFade::Stop
                // S 004d22c0 calls the target's Hide when the fade's target alpha is 0 (and sets the opacity back to 1, which
                // the next fade-in, starting from 0 with no fade running, replaces)
                if (to == 0) e.View.Visible = false;
            }
        }
        e.View.Modulate = new Color(1, 1, 1, e.Alpha);
    }

    // UpdateFromBuilding S 006403c0: the building's state from its content, the missing goods' pictures
    // (UpdateMissingGoodIcons S 0063fd10)
    void Refresh(OverlayContent content, in BuildingOverlayContent shown, BuildingOverlayView view)
    {
        var state = InfoMapRules.Building(shown.Input);
        missing.Clear();
        for (int i = 0; i < shown.GoodsCount; i++)
        {
            var good = content.Goods[shown.GoodsStart + i];
            missing.Add(GoodIcon(good.Definition is GoodDef gd ? gd.Name : good.Key) ?? (emptyGoodTexture ??= ui.Picture(emptyGood)));
        }
        view.Apply(state, missing);
    }

    // by the good's name as asked, so that a name with spaces is not replaced again in every frame
    Texture2D? GoodIcon(string name)
    {
        if (goodIcons.TryGetValue(name, out var t)) return t;
        var key = name.Replace(' ', '_');
        t = goodPictures.TryGetValue(key, out var p) ? ui.Picture(p) : null;
        goodIcons[name] = t;
        return t;
    }
}
