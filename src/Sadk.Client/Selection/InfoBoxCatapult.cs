using Core.Game.Village;
using Godot;
using Core.Game.Rendering.Buildings;
using Core.Game.Rendering.Hud;
using Core.Game.Rendering.Panels;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the catapult box (<c>InfoBoxCatapult</c>, kind 0xe, <c>menuingame.xml &lt;infoboxCatapult&gt;</c>) shows
/// (<c>InfoBoxCatapult::Update</c> S 006329f0).
/// </summary>
[ModApi(Since = "0.3")]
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
    /// selection otherwise, which <see cref="SelectionRules"/> never gives this kind): the health, the stones and the target (the
    /// headline and the worker are the part's, <see cref="CatapultBoxPart"/>).
    /// </summary>
    [ReadsWorld]
    public static CatapultBoxContent Content(IWorldView world, IBuildingView b)
    {
        var stones = new List<GoodSlot>();
        var stock = new SortedDictionary<Sadk.Engine.Registry.RegistryEntry, int>(Core.Game.Logic.GoodOrder.Instance);
        foreach (var (good, n) in b.InputStock.Concat(b.OutputStock)) stock[good] = stock.GetValueOrDefault(good) + n;
        foreach (var (good, n) in stock)
            for (int i = 0; i < n; i++) stones.Add(new GoodSlot(good, Amount: 1));
        foreach (var r in b.Requests)
            stones.Add(r.OnTheWay ? new GoodSlot(r.Good, Amount: 1, Arrow: true, Unit: r.Package) : new GoodSlot(r.Good, NotAvailable: true));
        world.TryGet<IMilitaryBuildingView>(b.Id, out var catapult);
        var target = catapult?.CatapultTarget ?? MapPos.None;
        bool inMap = world.Map is { } map && map.InMap(target);
        var at = inMap ? catapult!.CatapultTargetBuilding : EntityId.None;
        return new CatapultBoxContent { Health = b.HitpointRatio, Stones = stones, TargetInMap = inMap, TargetBuilding = at };
    }

    /// <summary>
    /// The catapult box's percent text (S 006329f0): the health ratio × 100.0 (the double S 007d8ff0, kept in the FPU) truncated
    /// (<c>__ftol2</c>), then <c>%</c>.
    /// </summary>
    public static string HealthPercent(float ratio) => $"{(long)((double)ratio * 100.0)}%";
}

/// <summary>
/// The catapult box's content (<see cref="CatapultBoxPart"/>): the catapult's values (<see cref="CatapultBoxContent"/>) and its
/// worker.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class CatapultShown : BoxContent
{
    public override bool HeadlineFromBuilding => true;

    /// <summary>
    /// The content shown; null without a selected building.
    /// </summary>
    public CatapultBoxContent? Content { get; set; }

    /// <summary>
    /// The worker's button (<c>worker</c>); null for a type without a worker.
    /// </summary>
    public GoodSlot? Worker { get; set; }

    public override void Read(IWorldView world, SelectionTarget target, int local)
    {
        base.Read(world, target, local);
        Content = null;
        Worker = null;
        if (target.Kind != GameSelection.Building || !world.TryGet<IBuildingView>(target.Id, out var b)) return;
        Content = InfoBoxCatapult.Content(world, b);
        Worker = InfoBoxContent.WorkerOf(world, b);
    }
}

/// <summary>
/// The catapult box (<c>InfoBoxCatapult</c>, kind 0xe; <c>InfoBoxCatapult::Update</c> S 006329f0): <see cref="Content"/> and the
/// worker (<c>GoodButton::SetFromBuildingWorker</c> S 006308b0).
/// </summary>
public sealed class CatapultBoxPart : InfoBoxPart<CatapultShown>
{
    /// <summary>
    /// The members (<c>InfoBoxCatapult::ctor</c> S 00632500, the parents read from the disassembly: each member's <c>Create</c>
    /// argument; <c>stones</c> with 12 buttons under <c>contStones</c>, counts and sorting off; <c>worker</c> under
    /// <c>contWorker</c>, <c>health</c> under <c>percent</c>, <c>miniIcon</c> under <c>health</c>), in the order its binder loads
    /// them (<c>LoadFromXml</c> S 00632060).
    /// </summary>
    public static readonly BoxMember[] Members =
    {
        new("target", "picture", null), new("textTarget", "label", "target"), new("textOwner", "label", "target"),
        new("separator", "picture", null), new("contStones", "picture", null), new("textStones", "label", "contStones"),
        new("stones", InfoBoxView.GoodListKind, "contStones", Items: InfoBoxCatapult.StoneButtons), new("contWorker", "picture", null),
        new("textWorker", "label", "contWorker"), new("worker", "goodbutton", "contWorker"), new("percent", "label", null),
        new("health", "progressbar", "percent"), new("miniIcon", "picture", "health"),
    };

    Texture2D? targetPicture;
    EntityId previewTarget = EntityId.None;

    /// <inheritdoc cref="CatapultShown.Content"/>
    public CatapultBoxContent? Content => Shown.Content;

    /// <inheritdoc cref="CatapultShown.Worker"/>
    public GoodSlot? Worker => Shown.Worker;

    /// <summary>
    /// The building whose picture the target shows, none while the layout's picture shows.
    /// </summary>
    public EntityId PreviewTarget => previewTarget;

    internal override bool ShowsAgain => Content is not null;

    // no cached target: the layout's picture until the refresh draws the new one
    internal override void Reopened()
    {
        previewTarget = EntityId.None;
        if (targetPicture is not null && View?.Member("target") is UiNode { ShapeNode: { } shape }) InfoBoxView.SetShapeTexture(shape, targetPicture);
    }

    // InfoBoxCatapult::Update S 006329f0
    public override void Refresh()
    {
        base.Refresh();
        if (View is not { } view || Content is not { } c) return;
        if (view.Member("percent") is UiNode { Label: { } text }) text.Text = InfoBoxCatapult.HealthPercent(c.Health);
        if (view.Member("health") is UiProgress bar) bar.Value = c.Health;
        view.SetEntries("stones", c.Stones);
        view.SetWorker("worker", Worker);
        if (view.Member("target") is not UiNode target || target.ShapeNode is not { } shape) return;
        targetPicture ??= InfoBoxView.ShapeTexture(shape);
        if (!c.TargetInMap)
        {
            // out of the map: no cached target, the layout's picture again (ui_ingame.dds with the mapping saved at load)
            previewTarget = EntityId.None;
            InfoBoxView.SetShapeTexture(shape, targetPicture);
            return;
        }
        // a building on the cell that is not the one shown: drawn once into a 128 × 128 picture and bound to the target
        if (!c.TargetBuilding.IsValid || c.TargetBuilding == previewTarget) return;
        previewTarget = c.TargetBuilding;
        if (view.Preview("CatapultTargetPreview", InfoBoxCatapult.PreviewSize) is { } preview && preview.Draw(c.TargetBuilding))
            InfoBoxView.SetShapeTexture(shape, preview.GetTexture());
    }
}

/// <remarks>
/// <para>
/// the boxes' previews of the world
/// </para>
/// </remarks>
public sealed partial class InfoBoxView
{
    /// <summary>
    /// The match's renderer: the catapult box draws its target and the ship-route box its ship with it
    /// (<see cref="CatapultTargetPreview"/>); null leaves the layout's picture.
    /// </summary>
    public MapRenderer? Renderer { get; set; }

    readonly Dictionary<string, CatapultTargetPreview> previews = new(StringComparer.Ordinal);

    /// <summary>
    /// The view's preview picture of a name (made on the first call, kept as long as the view), null without a renderer.
    /// </summary>
    public CatapultTargetPreview? Preview(string name, int size)
    {
        if (Renderer is null) return null;
        if (previews.TryGetValue(name, out var preview)) return preview;
        preview = new CatapultTargetPreview(Renderer, size) { Name = name };
        AddChild(preview);
        previews[name] = preview;
        return preview;
    }

    /// <summary>
    /// The texture a picture widget's shape shows.
    /// </summary>
    public static Texture2D? ShapeTexture(Control shape) => shape switch
    {
        TextureRect r => r.Texture,
        NinePatchRect n => n.Texture,
        _ => null,
    };

    /// <summary>
    /// <c>Shape::BindTexture</c> S 004a86d0 maps the whole picture (mapping +0x18 = 0, 0, width, height; size +0x3c/+0x44) and keeps
    /// the borders (+0x80..+0x8c) and the stretch byte (+0x90); <c>UiSprite_RenderToOwnerRect</c> S 004aa310 →
    /// <c>Shape::DrawSliced</c> S 004a8f70 then draws the bound picture's corners at their source size and its edges and centre
    /// tiled (the layout's <c>&lt;target&gt;&lt;shape&gt;</c> has border 16 and no stretch) [known].
    /// <para>[TODO] S 004a8f70: the last partial tile squeezes the whole source tile into the remaining width; Godot's TileFit
    /// only approximates it.</para>
    /// </summary>
    public static void SetShapeTexture(Control shape, Texture2D? picture)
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
        renderer.Services.Get<IBuildingPlaces>()?.WorldBounds(building.Value) is { } box && DrawBounds(box, $"building {building}");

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
        PreviewTiming.Measure(this, $"{Name} of {what}");
        GD.Print($"core.game.select: {Name} of {what}: box {box.Position} + {box.Size}");
        return true;
    }
}
