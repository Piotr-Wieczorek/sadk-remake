using System.Xml.Linq;
using Godot;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;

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
        // the running fade's target opacity (1 in, 0 out), null when idle (the overlay's owned animations)
        public float? Fade;
    }

    // a building's stocked and missing goods, kept for the next building
    readonly HashSet<RegistryEntry> inStock = new();
    readonly List<RegistryEntry> wanted = new();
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
    public InfoOverlayPanel(UiBuilder ui, XDocument? templates, Panels.IconConfig icons, Func<IWorldView> world, MapGeometry geometry, int local,
                            Func<EntityId, Vector3?>? characterTop = null, PlayerPalette? palette = null)
    {
        this.ui = ui;
        this.world = world;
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
                AddBuilding(a.Id);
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
        var w = world();
        if (w.Map is not { } map) return;
        var all = new GridRect(0, 0, map.Width - 1, map.Height - 1);
        var ids = new List<EntityId>();
        w.Query(EntityKind.Building, all, ids);
        foreach (var id in ids)
            if (w.TryGet<IBuildingView>(id, out var b) && b.Owner == local) AddBuilding(id);
        ids.Clear();
        w.Query(EntityKind.Fight, all, ids);
        foreach (var id in ids) AddFight(id);
        ids.Clear();
        w.Query(EntityKind.Settler, all, ids);
        foreach (var id in ids)
            if (w.TryGet<ISoldierView>(id, out var s) && s.InFight) AddSoldier(id);
    }

    void AddBuilding(EntityId id)
    {
        if (overlays.ContainsKey(id) || !world().TryGet<IBuildingView>(id, out var b) || b.Type?.Definition is not BuildingDef def) return;
        var view = new BuildingOverlayView(ui, layout) { Visible = false };
        AddChild(view);
        overlays[id] = new Entry
        {
            View = view, Kind = OverlayKind.Building, Category = InfoMapRules.BuildingCategory(def), Anchor = CellPoint(b.Cell),
            Lift = InfoMapRules.Lift(def.Size, layout.Lift.Small, layout.Lift.Medium, layout.Lift.Large),
        };
        // CreateBuildingOverlay S 0061f980: filled once at creation (UpdateFromBuilding)
        Refresh(world(), id, view);
    }

    // CreateSoldierOverlay S 0061f770: made, filled once (UpdateHealthAndColor), category 1
    void AddSoldier(EntityId id)
    {
        if (overlays.ContainsKey(id) || !world().TryGet<ISoldierView>(id, out _)) return;
        var view = new SoldierOverlayView(ui, soldierTemplate) { Visible = false };
        AddChild(view);
        overlays[id] = new Entry { View = view, Kind = OverlayKind.Soldier, Category = InfoMapRules.Military };
        RefreshSoldier(world(), id, view);
    }

    // CreateFightOverlay S 0061f830: made, filled once (UpdateDisplay), category 4
    void AddFight(EntityId id)
    {
        if (overlays.ContainsKey(id) || !world().TryGet<IFightView>(id, out _)) return;
        var view = new FightOverlayView(ui, fightTemplate) { Visible = false };
        AddChild(view);
        overlays[id] = new Entry { View = view, Kind = OverlayKind.Fight, Category = InfoMapRules.Fights };
        RefreshFight(world(), id, view);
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
        if (overlays.Count == 0 || GetViewport().GetCamera3D() is not { } camera) return;
        var viewport = GetViewportRect().Size;
        var w = world();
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
                    // UpdateWorldPosition S 0063e310: no cell or no target hides it at once
                    if (!w.TryGet<IFightView>(id, out var f) || f.Cell == MapPos.None || !f.Target.IsValid)
                    {
                        Hide(e);
                        Advance(e, delta);
                        continue;
                    }
                    e.Anchor = CellPoint(f.Cell);
                    e.Lift = w.TryGet<IBuildingView>(f.Target, out var t) && t.Type?.Definition is BuildingDef td
                        ? InfoMapRules.Lift(td.Size, fightLift.Small, fightLift.Medium, fightLift.Large) : 0f;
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
            // the content is refreshed in every frame while the overlay shows (S 00641030, S 0063de50, S 0063e2d0); the views apply
            // only what changed, so an overlay whose building did not change costs a few reads and makes no garbage
            if (!e.View.Visible) continue;
            switch (e.View)
            {
                case BuildingOverlayView b: Refresh(w, id, b); break;
                case SoldierOverlayView s: RefreshSoldier(w, id, s); break;
                case FightOverlayView fv: RefreshFight(w, id, fv); break;
            }
        }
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

    // OverlaySoldier::UpdateHealthAndColor S 0063dd30: the life points over the soldier good's health, the owner's colour
    void RefreshSoldier(IWorldView w, EntityId id, SoldierOverlayView view)
    {
        if (!w.TryGet<ISoldierView>(id, out var s)) return;
        int health = (s.Type?.Definition as GoodDef)?.Soldier?.Health ?? 0;
        int colour = w.View<IPlayersView>()?.PlayerOf(s.Owner).ColorIndex ?? s.Owner;
        // the original indexes its table without a check; an index outside it keeps the dot's colour [the remake's own guard]
        view.Apply(InfoMapRules.HealthRatio(s.LifePoints, health), colour >= 0 && colour < playerColours.Count ? playerColours[colour] : null);
    }

    // OverlayFight::UpdateDisplay S 0063e190: the target's name, the swords, the clock
    void RefreshFight(IWorldView w, EntityId id, FightOverlayView view)
    {
        if (!w.TryGet<IFightView>(id, out var f)) return;
        IBuildingView? target = f.Target.IsValid && w.TryGet<IBuildingView>(f.Target, out var t) ? t : null;
        int destroy = target is not null && w.TryGet<IMilitaryBuildingView>(f.Target, out var m) ? m.DestroyCountdown : -1;
        var clock = InfoMapRules.FightClock(f.AttackerPlayer == local, f.Ending, f.EndCountdown, target is not null,
            target?.Owner == local, destroy);
        view.Apply((target?.Type?.Definition as BuildingDef)?.Name, clock);
    }

    // UpdateFromBuilding S 006403c0: the building's state from the views
    void Refresh(IWorldView w, EntityId id, BuildingOverlayView view)
    {
        if (!w.TryGet<IBuildingView>(id, out var b) || b.Type?.Definition is not BuildingDef def) return;
        var input = Input(w, id, b, def);
        var state = InfoMapRules.Building(input);
        missing.Clear();
        if (state.MissingGoods)
        {
            // UpdateMissingGoodIcons S 0063fd10: the requested goods with no delivery on its way that are not in the stock,
            // once each, in the goods' order, at most ten
            inStock.Clear();
            foreach (var (good, amount) in b.InputStock)
                if (amount > 0) inStock.Add(good);
            wanted.Clear();
            var requests = b.Requests;
            for (int i = 0; i < requests.Count; i++)                // by index: a list's enumerator through its interface is garbage
            {
                var r = requests[i];
                if (!r.OnTheWay && !inStock.Contains(r.Good) && !wanted.Contains(r.Good)) wanted.Add(r.Good);
            }
            wanted.Sort(static (x, y) => x.Id.CompareTo(y.Id));
            for (int i = 0; i < wanted.Count && i < BuildingOverlayView.GoodIconCount; i++)
            {
                var good = wanted[i];
                missing.Add(GoodIcon(good.Definition is GoodDef gd ? gd.Name : good.Key) ?? (emptyGoodTexture ??= ui.Picture(emptyGood)));
            }
        }
        view.Apply(state, missing);
    }

    BuildingOverlayInput Input(IWorldView w, EntityId id, IBuildingView b, BuildingDef def)
    {
        int swords = 0, bows = 0;
        bool attacked = false;
        if (def.Military.Casern || def.Military.TerritoryBuilding)
        {
            // the garrison's soldiers by kind, plus the soldiers the store holds as goods: per kind every level's soldier good
            // of the building's tribe (MilitaryConfig::GetSoldierId over SoldierLevelRange) counted in Depot+0x28
            if (w.TryGet<IMilitaryBuildingView>(id, out var m))
            {
                var garrison = m.Garrison;
                for (int i = 0; i < garrison.Count; i++)
                    if (w.TryGet<ISoldierView>(garrison[i], out var sv)) { if (sv.SoldierKind == 0) swords++; else if (sv.SoldierKind == 1) bows++; }
                attacked = m.UnderAttackBy.IsValid;
            }
            var kinds = SoldierGoods(w, b.Tribe);
            foreach (var (good, amount) in b.OutputStock)
                if (kinds.TryGetValue(good, out int kind)) { if (kind == 0) swords += amount; else if (kind == 1) bows += amount; }
        }
        float? productivity = w.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(id, out var pr) ? pr : null;
        // the effective construction (Building::GetEffectiveConstruction S 0055bf90): the upgrade's while one runs
        bool upgrading = b.Upgrading;
        // a barracks' coin icon: its soldier training's promotion (SoldierTraining+0x10 SoldierUpgrade, +4 enabled) is off
        bool coinsOff = def.Military.Casern && w.TryGet<ISoldierTrainingView>(id, out var training) && !training.UpgradeEnabled;
        return new BuildingOverlayInput
        {
            Name = def.Name,
            RemainingA = upgrading ? b.UpgradeRemainingA : b.RemainingA, RemainingB = upgrading ? b.UpgradeRemainingB : b.RemainingB,
            Paused = b.Paused, BuilderMissing = !b.Builder.IsValid,
            Catapult = def.Military.Catapult, WorkerLimit = def.Production.WorkerLimit, HasProductivity = def.Production.Productivity,
            Casern = def.Military.Casern, Depot = def.Depot, TerritoryBuilding = def.Military.TerritoryBuilding,
            Plants = def.Production.PlantingDeposit?.Entry is not null, Produces = def.Production.Product.Good?.Entry is not null,
            Workers = b.WorkerCount, ProductionEnabled = b.ProductionEnabled, CoinUpgradeOff = coinsOff,
            Swordsmen = swords, Bowmen = bows, UnderAttack = attacked, HitpointRatio = b.HitpointRatio, Productivity = productivity,
        };
    }

    readonly Dictionary<RegistryEntry, Dictionary<RegistryEntry, int>> soldierGoods = new();
    static readonly Dictionary<RegistryEntry, int> NoSoldierGoods = new();

    // the soldier goods of a tribe and their kinds (the military config's tables, mi_setSoldierId)
    Dictionary<RegistryEntry, int> SoldierGoods(IWorldView w, RegistryEntry? tribe)
    {
        if (tribe is null) return NoSoldierGoods;
        if (soldierGoods.TryGetValue(tribe, out var map)) return map;
        map = new Dictionary<RegistryEntry, int>();
        if (w.Config<MilitaryConfigDef>(BaseKinds.MilitaryConfigKey) is { } config && tribe.Definition is TribeDef t)
            for (int kind = 0; kind < config.SoldierKinds.Count; kind++)
                foreach (var level in config.SoldierKinds[kind].Levels)
                    if (level.Soldier.TryGetValue(t, out var good) && good.Entry is { } g) map.TryAdd(g, kind);
        return soldierGoods[tribe] = map;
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
