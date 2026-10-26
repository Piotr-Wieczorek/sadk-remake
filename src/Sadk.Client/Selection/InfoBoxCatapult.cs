using Core.Game.Village;
using Godot;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the catapult box (<c>InfoBoxCatapult</c>, kind 0xe, <c>menuingame.xml &lt;infoboxCatapult&gt;</c>) shows
/// (<c>InfoBoxCatapult::Update</c> S 006329f0).
/// </summary>
public sealed record CatapultBoxContent
{
    /// <summary>
    /// <c>Hitpoints::GetRatio</c> S 0055b850 of the building: the <c>health</c> bar and the <c>percent</c> text.
    /// </summary>
    public float Health { get; init; } = 1f;

    /// <summary>
    /// <c>stones</c> (<c>GoodList::SetFromCountMapAndPendingGoods</c> S 0064a3b0 without a filter): one unit per good of the input
    /// and output stock merged in good order (<c>nMenu_GoodList_MergeGoodCountMaps</c> S 006497e0), then the open requests in
    /// filing order (on the way amount 1 with the arrow, else amount 0 "not available"); the list neither sorts nor counts.
    /// </summary>
    public IReadOnlyList<GoodSlot> Stones { get; init; } = Array.Empty<GoodSlot>();

    /// <summary>
    /// The catapult's target cell (<c>Catapult+0x08</c>) lies in the map; false: the <c>target</c> picture shows the layout's own
    /// picture again.
    /// </summary>
    public bool TargetInMap { get; init; }

    /// <summary>
    /// The building anchored on the target cell (<c>NVillage::System::FindBuildingAtOrNearest(cell, 0)</c> S 00558890), none when
    /// the cell holds none.
    /// </summary>
    public EntityId TargetBuilding { get; init; } = EntityId.None;
}

/// <summary>
/// The catapult box's content from the world's views and core.game's catapult state (a presentation read: the target cell
/// <c>Catapult+0x08</c> is not in the engine's views, which carry the aim <c>+0x10</c>).
/// </summary>
public static class InfoBoxCatapult
{
    /// <summary>
    /// <c>stones</c>' buttons before the layout (<c>InfoBoxCatapult::ctor</c> S 00632500: <c>InitWithItemCount(12, contStones)</c>);
    /// the layout's <c>count="4"</c> sets four (<c>GoodList::LoadFromXml</c> S 0064b270, <c>SetItemCount</c> S 00649630).
    /// </summary>
    public const int StoneButtons = 12;

    /// <summary>
    /// The size of the target's picture (<c>ScreenPickHelper::RenderObjectPreview(object, 0x80, 0x80, 1)</c>, S 006329f0).
    /// </summary>
    public const int PreviewSize = 0x80;

    /// <summary>
    /// <c>InfoBoxCatapult::Update</c> S 006329f0 for a building whose type is a catapult (property <c>+0xb0</c>; the box resets the
    /// selection otherwise, which <see cref="SelectionRules"/> never gives this kind): the headline (set by
    /// <see cref="InfoBoxContent.For"/>), the health, the stones, the worker (<c>GoodButton::SetFromBuildingWorker</c>
    /// S 006308b0) and the target.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, IBuildingView b, InfoBoxContent content)
    {
        var stones = new List<GoodSlot>();
        var stock = new SortedDictionary<Sadk.Engine.Registry.RegistryEntry, int>(Core.Game.Logic.GoodOrder.Instance);
        foreach (var (good, n) in b.InputStock.Concat(b.OutputStock)) stock[good] = stock.GetValueOrDefault(good) + n;
        foreach (var (good, n) in stock)
            for (int i = 0; i < n; i++) stones.Add(new GoodSlot(good, Amount: 1));
        foreach (var r in b.Requests)
            stones.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, NotAvailable: true));
        var target = world.TryGet<Building>(b.Id, out var building) ? building.Military.Catapult.Target : MapPos.None;
        bool inMap = world.Map is { } map && map.InMap(target);
        var at = inMap ? world.View<VillageSystem>()?.BuildingAt(target)?.Id ?? EntityId.None : EntityId.None;
        return content with
        {
            Worker = InfoBoxContent.WorkerOf(world, b),
            Catapult = new CatapultBoxContent { Health = b.HitpointRatio, Stones = stones, TargetInMap = inMap, TargetBuilding = at },
        };
    }

    /// <summary>
    /// The catapult box's percent text (S 006329f0): the health ratio × 100.0 (the double S 007d8ff0, kept in the FPU) truncated
    /// (<c>__ftol2</c>), then <c>%</c>.
    /// </summary>
    public static string HealthPercent(float ratio) => $"{(long)((double)ratio * 100.0)}%";
}

// the catapult box's members
public sealed partial class InfoBoxView
{
    /// <summary>
    /// The match's renderer: the catapult box draws its target with it (<see cref="CatapultTargetPreview"/>); null leaves the
    /// layout's picture.
    /// </summary>
    public MapRenderer? Renderer { get; set; }

    CatapultTargetPreview? targetPreview;
    Texture2D? targetPicture;
    EntityId previewTarget = EntityId.None;

    /// <summary>
    /// The building whose picture the catapult box shows (<c>InfoBoxCatapult+0x4a20</c>), none when it shows the layout's.
    /// </summary>
    public EntityId CatapultPreviewTarget => previewTarget;

    /// <summary>
    /// The members of the catapult box (<c>InfoBoxCatapult::ctor</c> S 00632500, the parents read from the disassembly: each
    /// member's <c>Create</c> argument; <c>stones</c> with 12 buttons under <c>contStones</c>, counts and sorting off;
    /// <c>worker</c> under <c>contWorker</c>, <c>health</c> under <c>percent</c>, <c>miniIcon</c> under <c>health</c>), in the
    /// order its binder loads them (<c>LoadFromXml</c> S 00632060).
    /// </summary>
    static IReadOnlyList<BoxMember>? CatapultMembers(int kind) => kind == SelectionKind.Catapult
        ? new BoxMember[]
        {
            new("target", "picture", null), new("textTarget", "label", "target"), new("textOwner", "label", "target"),
            new("separator", "picture", null), new("contStones", "picture", null), new("textStones", "label", "contStones"),
            new("stones", GoodListKind, "contStones", Items: InfoBoxCatapult.StoneButtons), new("contWorker", "picture", null),
            new("textWorker", "label", "contWorker"), new("worker", "goodbutton", "contWorker"), new("percent", "label", null),
            new("health", "progressbar", "percent"), new("miniIcon", "picture", "health"),
        }
        : null;

    // InfoBoxCatapult::Update S 006329f0
    void RefreshCatapult(InfoBoxContent content)
    {
        if (content.Catapult is not { } c) return;
        if (members.GetValueOrDefault("percent") is UiNode { Label: { } text }) text.Text = InfoBoxCatapult.HealthPercent(c.Health);
        if (members.GetValueOrDefault("health") is UiProgress bar) bar.Value = c.Health;
        SetFixedEntries("stones", c.Stones);
        SetWorker("worker", content.Worker);
        if (members.GetValueOrDefault("target") is not UiNode target || target.ShapeNode is not { } shape) return;
        targetPicture ??= ShapeTexture(shape);
        if (!c.TargetInMap)
        {
            // out of the map: no cached target, the layout's picture again (ui_ingame.dds with the mapping saved at load)
            previewTarget = EntityId.None;
            SetShapeTexture(shape, targetPicture);
            return;
        }
        // a building on the cell that is not the one shown: drawn once into a 128 × 128 picture and bound to the target
        if (!c.TargetBuilding.IsValid || c.TargetBuilding == previewTarget) return;
        previewTarget = c.TargetBuilding;
        if (Renderer is null) return;
        if (targetPreview is null)
        {
            targetPreview = new CatapultTargetPreview(Renderer);
            AddChild(targetPreview);
        }
        if (targetPreview.Draw(c.TargetBuilding)) SetShapeTexture(shape, targetPreview.GetTexture());
    }

    static Texture2D? ShapeTexture(Control shape) => shape switch
    {
        TextureRect r => r.Texture,
        NinePatchRect n => n.Texture,
        _ => null,
    };

    // Shape::BindTexture S 004a86d0 maps the whole picture (mapping +0x18 = 0, 0, width, height; size +0x3c/+0x44) and keeps the
    // borders (+0x80..+0x8c) and the stretch byte (+0x90); UiSprite_RenderToOwnerRect S 004aa310 → Shape::DrawSliced S 004a8f70
    // then draws the bound picture's corners at their source size and its edges and centre tiled (the layout's <target><shape>
    // has border 16 and no stretch) [known]. [TODO] S 004a8f70: the last partial tile squeezes the whole source tile into the
    // remaining width; Godot's TileFit only approximates it
    static void SetShapeTexture(Control shape, Texture2D? picture)
    {
        if (shape is TextureRect r) r.Texture = picture;
        else if (shape is NinePatchRect n) n.Texture = picture;
    }
}

/// <summary>
/// The catapult box's target picture (<c>ScreenPickHelper::RenderObjectPreview(object, 0x80, 0x80, 1)</c> S 0068cae0, called by
/// <c>InfoBoxCatapult::Update</c> S 006329f0 when the target building changes): the scene drawn once into a 128 × 128 picture by
/// a camera framing the building's render instance (<c>BuildingRenderer::GetInstanceByUnique</c>), the same camera rule as the
/// selection picture (<see cref="SelectionPreviewCamera"/>). Godot-first: a <see cref="SubViewport"/> sharing the match's world.
/// The ship-route box draws its ship's picture the same way (<c>ScreenPickHelper::RenderShipPreview(ship, 0x80, 0x80, 1)</c>
/// S 0068cb60: the ship's world box into the same preview target, <see cref="DrawBounds"/>).
/// </summary>
public sealed partial class CatapultTargetPreview : SubViewport
{
    readonly MapRenderer renderer = null!;
    readonly Camera3D camera = null!;

    public CatapultTargetPreview() { }

    public CatapultTargetPreview(MapRenderer renderer, int size = InfoBoxCatapult.PreviewSize)
    {
        Name = "CatapultTargetPreview";
        this.renderer = renderer;
        Size = new Vector2I(size, size);
        RenderTargetUpdateMode = UpdateMode.Disabled;
        camera = new Camera3D { Name = "PreviewCamera", Near = SelectionPreviewCamera.Near, Far = SelectionPreviewCamera.Far, Current = true };
        AddChild(camera);
    }

    /// <summary>
    /// Draws the building once; false when it has no render instance (the original then binds nothing).
    /// </summary>
    public bool Draw(EntityId building) =>
        renderer.Layer<BuildingLayer>()?.WorldBounds(building.Value) is { } box && DrawBounds(box, $"building {building}");

    /// <summary>
    /// Draws a world box once (<c>S2CG::Scene::RenderPreviewTexture</c> S 00681300 with the box); false while the renderer is not
    /// in the tree.
    /// </summary>
    public bool DrawBounds(Aabb box, string what)
    {
        if (!renderer.IsInsideTree()) return false;
        var main = renderer.Camera;
        World3D = renderer.GetWorld3D();
        camera.Fov = main.Fov;
        camera.KeepAspect = main.KeepAspect;
        camera.CullMask = main.CullMask;
        camera.Environment = main.Environment;
        camera.Attributes = main.Attributes;
        var (eye, at) = SelectionPreviewCamera.Fit(main.GlobalPosition, -main.GlobalBasis.Z, main.Fov, box);
        camera.LookAtFromPosition(eye, at, Vector3.Up);
        RenderTargetUpdateMode = UpdateMode.Once;
        GD.Print($"core.game.select: {Name} of {what}: box {box.Position} + {box.Size}");
        return true;
    }
}
