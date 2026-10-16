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
/// ingame-ui.md §3.8.6, hud-panels.md §3.6.1) with its building overlays (<see cref="BuildingOverlayView"/>).
/// <para>
/// Layers (<c>OverlayPanel::SetLayerEnabled</c> S 0061fa40): five switches; 2, 3 and 4 are on from the start
/// (<c>LoadFromXml</c> S 0061fc60), 0 and 1 are toggled by <c>btInfoMap2</c> (hotkey <c>e</c>) and <c>btInfoMap3</c>
/// (<c>m</c>) (<c>nMenu::Game::OnButtonClick</c> S 005eb850, <c>ToggleLayer</c> S 0061faf0). An overlay shows while its anchor
/// projects onto the screen and its category's layer is on, fading in or out over 0.2 s (<c>Overlay::SetWorldPosition</c>
/// S 0063d870); it is placed with its centre on the anchor, lifted by a fraction of the screen height, and never scaled.
/// The panel's <c>alphaPlane</c> has no shape in the layout and draws nothing; it is not built.
/// </para>
/// <para>
/// Building overlays (<c>CreateBuildingOverlay</c> S 0061f980, from the building-created callback S 005ead80) exist for the
/// local human player's buildings only, category 1 for the military types (<see cref="InfoMapRules.BuildingCategory"/>), else
/// 0; the anchor is the building's cell on the terrain (<c>SetWorldCellWithSizeOffset</c> S 0063e770), lifted by its size
/// (<see cref="InfoMapRules.Lift"/>). The content is refreshed every frame while the overlay shows
/// (<c>UpdateFromBuilding</c> S 006403c0, <see cref="InfoMapRules.Building"/>).
/// </para>
/// <para>
/// Not built yet: the soldier overlays (category 1: a health bar and the owner's colour for every soldier in a fight,
/// <c>OverlaySoldier</c> S 0063dd30; the remake's views give no character height to anchor them at) and the fight overlays
/// (category 4, always on: <c>OverlayFight</c> S 0063e190).
/// </para>
/// </summary>
public sealed partial class InfoOverlayPanel : Control
{
    /// <summary>
    /// The icon set of the missing goods (<c>iconconfig.xml &lt;SmallRedGoods&gt;</c>, IconConfig <c>smallRedGoodIcons</c>).
    /// </summary>
    public const string SmallRedGoods = "SmallRedGoods";

    readonly UiBuilder ui = null!;
    readonly BuildingOverlayLayout layout = null!;
    readonly Func<IWorldView> world = null!;
    readonly MapGeometry geometry = null!;
    readonly int local;
    readonly Dictionary<string, Texture2D?> goodIcons = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, UiPicture> goodPictures = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<EntityId, Entry> overlays = new();
    readonly bool[] layers = InfoMapRules.StartLayers();

    sealed class Entry
    {
        public BuildingOverlayView View = null!;
        public int Category;
        public Vector3 Anchor;
        public float Lift;
        public float Alpha;
    }

    public InfoOverlayPanel() { }

    /// <param name="ui">builds the overlays from <c>templates.xml</c></param>
    /// <param name="templates">the document <c>templates.xml</c></param>
    /// <param name="iconConfig">the document <c>iconconfig.xml</c> (the missing goods' icons)</param>
    /// <param name="world">the world whose views are read</param>
    /// <param name="geometry">the shown map's geometry</param>
    /// <param name="local">the local player</param>
    public InfoOverlayPanel(UiBuilder ui, XDocument? templates, XDocument? iconConfig, Func<IWorldView> world, MapGeometry geometry, int local)
    {
        this.ui = ui;
        this.world = world;
        this.geometry = geometry;
        this.local = local;
        layout = new BuildingOverlayLayout(ui.Templates, templates);
        Name = "OverlayPanel";
        MouseFilter = MouseFilterEnum.Ignore;
        SetAnchorsPreset(LayoutPreset.FullRect);
        foreach (var e in iconConfig?.Root?.Element(SmallRedGoods)?.Elements() ?? Enumerable.Empty<XElement>())
        {
            var texture = (string?)e.Attribute("texture");
            if (texture is null || BuildMenuLayout.Pair(e, "pos") is not { } pos || BuildMenuLayout.Pair(e, "size") is not { } size) continue;
            goodPictures.TryAdd(e.Name.LocalName, new UiPicture($"game/gfx/{texture}.dds", new Rect2(pos, size)));
        }
    }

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
    /// The building overlays.
    /// </summary>
    public int Count => overlays.Count;

    /// <summary>
    /// The overlays shown now (fully or fading).
    /// </summary>
    public IEnumerable<(EntityId Building, BuildingOverlayView View)> Shown =>
        overlays.Where(o => o.Value.View.Visible).Select(o => (o.Key, o.Value.View));

    /// <summary>
    /// A building appeared or went: the local player's buildings get an overlay (S 0061f980), a removed one loses it
    /// (S 005eadb0).
    /// </summary>
    public void Apply(SimEvent e)
    {
        if (e is BuildingAdded a && a.Owner == local) Add(a.Id);
        else if (e is EntityRemoved r && r.Kind == EntityKind.Building) Remove(r.Id);
    }

    /// <summary>
    /// Takes the local player's buildings the world holds now (the match's start).
    /// </summary>
    public void Sync()
    {
        var w = world();
        if (w.Map is not { } map) return;
        var ids = new List<EntityId>();
        w.Query(EntityKind.Building, new GridRect(0, 0, map.Width - 1, map.Height - 1), ids);
        foreach (var id in ids)
            if (w.TryGet<IBuildingView>(id, out var b) && b.Owner == local) Add(id);
    }

    void Add(EntityId id)
    {
        if (overlays.ContainsKey(id) || !world().TryGet<IBuildingView>(id, out var b) || b.Type?.Definition is not BuildingDef def) return;
        var view = new BuildingOverlayView(ui, layout) { Visible = false };
        AddChild(view);
        var anchor = geometry.CellCenter(b.Cell);
        anchor.Y = geometry.HeightAt(anchor.X, anchor.Z);
        overlays[id] = new Entry
        {
            View = view, Category = InfoMapRules.BuildingCategory(def), Anchor = anchor,
            Lift = InfoMapRules.Lift(def.Size, layout.Lift.Small, layout.Lift.Medium, layout.Lift.Large),
        };
    }

    void Remove(EntityId id)
    {
        if (!overlays.Remove(id, out var e)) return;
        e.View.QueueFree();
    }

    public override void _Process(double delta)
    {
        if (overlays.Count == 0 || GetViewport().GetCamera3D() is not { } camera) return;
        var viewport = GetViewportRect().Size;
        var w = world();
        foreach (var (id, e) in overlays)
        {
            var p = camera.UnprojectPosition(e.Anchor);
            bool show = layers[e.Category] && InfoMapRules.OnScreen(p, viewport, !camera.IsPositionBehind(e.Anchor));
            // Overlay::SetWorldPosition S 0063d870: placed every frame, faded in or out linearly over 0.2 s
            e.View.Position = InfoMapRules.Corner(p, e.View.Size, e.Lift, viewport.Y);
            float target = show ? 1 : 0;
            if (e.Alpha != target)
                e.Alpha = Mathf.MoveToward(e.Alpha, target, (float)delta / InfoMapRules.FadeSeconds);
            e.View.Modulate = new Color(1, 1, 1, e.Alpha);
            e.View.Visible = e.Alpha > 0;
            if (e.View.Visible) Refresh(w, id, e.View);
        }
    }

    // UpdateFromBuilding S 006403c0: the building's state from the views
    void Refresh(IWorldView w, EntityId id, BuildingOverlayView view)
    {
        if (!w.TryGet<IBuildingView>(id, out var b) || b.Type?.Definition is not BuildingDef def) return;
        var input = Input(w, id, b, def);
        var state = InfoMapRules.Building(input);
        var missing = new List<Texture2D?>();
        if (state.MissingGoods)
        {
            // UpdateMissingGoodIcons S 0063fd10: the requested goods with no delivery on its way that are not in the stock,
            // once each, in the goods' order, at most ten
            var stock = b.InputStock.Where(kv => kv.Value > 0).Select(kv => kv.Key).ToHashSet();
            foreach (var good in b.Requests.Where(r => !r.OnTheWay).Select(r => r.Good).Where(g => !stock.Contains(g)).Distinct()
                         .OrderBy(g => g.OriginalId ?? int.MaxValue).Take(BuildingOverlayView.GoodIconCount))
                missing.Add(GoodIcon(good.Definition is GoodDef gd ? gd.Name : good.Key));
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
                foreach (var s in m.Garrison)
                    if (w.TryGet<ISoldierView>(s, out var sv)) { if (sv.SoldierKind == 0) swords++; else if (sv.SoldierKind == 1) bows++; }
                attacked = m.UnderAttackBy.IsValid;
            }
            var kinds = SoldierGoods(w, b.Tribe);
            foreach (var (good, amount) in b.OutputStock)
                if (kinds.TryGetValue(good, out int kind)) { if (kind == 0) swords += amount; else if (kind == 1) bows += amount; }
        }
        float? productivity = w.View<IStatisticsView>() is { } stats && stats.TryGetProductivity(id, out var pr) ? pr : null;
        return new BuildingOverlayInput
        {
            Name = def.Name,
            RemainingA = b.UnderConstruction ? b.RemainingA : 0, RemainingB = b.UnderConstruction ? b.RemainingB : 0,
            Paused = b.Paused,
            Catapult = def.Military.Catapult, WorkerLimit = def.Production.WorkerLimit, HasProductivity = def.Production.Productivity,
            Casern = def.Military.Casern, Depot = def.Depot, TerritoryBuilding = def.Military.TerritoryBuilding,
            Plants = def.Production.PlantingDeposit?.Entry is not null, Produces = def.Production.Product.Good?.Entry is not null,
            Workers = b.WorkerCount, ProductionEnabled = b.ProductionEnabled,
            Swordsmen = swords, Bowmen = bows, UnderAttack = attacked, HitpointRatio = b.HitpointRatio, Productivity = productivity,
        };
    }

    readonly Dictionary<RegistryEntry, Dictionary<RegistryEntry, int>> soldierGoods = new();

    // the soldier goods of a tribe and their kinds (the military config's tables, mi_setSoldierId)
    Dictionary<RegistryEntry, int> SoldierGoods(IWorldView w, RegistryEntry? tribe)
    {
        if (tribe is null) return new();
        if (soldierGoods.TryGetValue(tribe, out var map)) return map;
        map = new Dictionary<RegistryEntry, int>();
        if ((w as World)?.Registry is { } r && r.TryGet(BaseKinds.Config, BaseKinds.MilitaryConfigKey, out var e)
            && e.Definition is MilitaryConfigDef config && tribe.Definition is TribeDef t)
            for (int kind = 0; kind < config.SoldierKinds.Count; kind++)
                foreach (var level in config.SoldierKinds[kind].Levels)
                    if (level.Soldier.TryGetValue(t, out var good) && good.Entry is { } g) map.TryAdd(g, kind);
        return soldierGoods[tribe] = map;
    }

    Texture2D? GoodIcon(string name)
    {
        var key = name.Replace(' ', '_');
        if (goodIcons.TryGetValue(key, out var t)) return t;
        t = goodPictures.TryGetValue(key, out var p) ? ui.Picture(p) : null;
        goodIcons[key] = t;
        return t;
    }
}
