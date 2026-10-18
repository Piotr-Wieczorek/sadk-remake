namespace Core.Game.Rendering.Goods;

/// <summary>
/// The characters' own items (animation-models.md §3.9, world-objects-rendering.md §3.1): the tool or weapon a settler holds
/// from its creation, the item of its profession's <c>gp_setGfxGoodId</c>, which the settler feed asks for
/// (<see cref="Characters.IAttachedItems"/>). Each is an item of this layer bound to its character for good, never a package:
/// it has an id of its own below every scaffold item's, is in no pile and never falls.
/// </summary>
public sealed partial class ItemLayer : Characters.IAttachedItems
{
    // the attached item's id: one per character, far below the scaffold items' (nextScaffoldItem counts down from -1)
    static long AttachedItemId(long character) => long.MinValue + character;

    /// <summary>
    /// <c>CharacterSettler::InitAttachedItem</c> S 006c7850: the item of the good (<c>ItemMgr::CreateItemForGood</c>) bound to
    /// the character's link bone (the settler definition's <c>link</c>, <c>SLOT_HandR</c> by default; the figure's own
    /// transform when the skeleton lacks it, as <c>UpdateAttachedItem</c> S 006c7760 then does), placed each frame at
    /// <c>bone × figure</c> while the figure is drawn. False when there is no map or the character has one.
    /// <para>
    /// Its visibility is the original's [known]: <c>InitAttachedItem</c> sets the record's <c>+0x14</c> to "the figure is
    /// visible (<c>CCharacter +0xc</c>, the cull result) and its movement's byte <c>+0x04</c> is set"; that byte is the fog of
    /// war's explored flag of the settler's cell (<c>CharacterMovement::Update</c> S 006c57b0: 1 while the fog-of-war overlay is
    /// off, else <c>Exploration::IsExplored</c> for the viewing player; <see cref="ExploredAt"/>). The record's <c>+0x58</c> = 1
    /// makes <c>Item::Update</c> S 006d0720 skip it, so nothing refreshes the visibility each frame: only
    /// <see cref="SetOverridden"/> and the figure's visibility changes (<c>CCharacter::SetVisible</c> S 006919b0, which writes
    /// the figure's visibility alone, without the explored flag, to the override item when one is held, else to this one) do.
    /// </para>
    /// <para>
    /// [TODO] S 006c7850: the animated flag (<c>ItemMgr::HasAnimatedType</c>) is not kept: the shipped
    /// <c>&lt;AnimatedItems&gt;</c> hold only a comment.
    /// </para>
    /// </summary>
    public bool Attach(long character, string good)
    {
        long id = AttachedItemId(character);
        if (!Create(id, good)) return false;
        var r = records[id];
        r.Character = character;
        r.Attached = true;
        r.Bone = Characters?.Get(character)?.Visual?.Link is { } link ? Characters.BoneIndex(character, link) : -1;
        r.FigureVisible = FigureDrawn(r);
        r.Hidden = !(r.FigureVisible && ExploredAt(character));
        moving.Add(r);
        Refresh(r);
        return true;
    }

    /// <summary>
    /// <c>CharacterSettler::SetOverrideItem</c> S 006c7460 for the attached item: hidden while an item is handed to the
    /// character (a carried package); when the hands are empty again it is shown when the figure is visible and its cell
    /// explored (<see cref="ExploredAt"/>), else hidden.
    /// </summary>
    public void SetOverridden(long character, bool overridden)
    {
        if (!records.TryGetValue(AttachedItemId(character), out var r)) return;
        r.Overridden = overridden;
        if (overridden) r.Hidden = true;
        else
        {
            r.FigureVisible = FigureDrawn(r);
            r.Hidden = !(r.FigureVisible && ExploredAt(character));
        }
        Refresh(r);
    }

    // CCharacter::SetVisible S 006919b0 on a change of the figure's visibility: the attached item takes it, unless an
    // override item is held (then that item takes it and this one stays hidden)
    void FigureVisibilityChanged(ItemRecord r, bool visible)
    {
        if (visible == r.FigureVisible) return;
        r.FigureVisible = visible;
        if (r.Overridden) return;
        r.Hidden = !visible;
        Refresh(r);
    }

    bool FigureDrawn(ItemRecord r) => Characters?.Get(r.Character) is { Drawn: true };

    /// <summary>
    /// The movement's byte <c>+0x04</c> (<c>CharacterMovement::Update</c> S 006c57b0): whether the settler's cell is explored
    /// for the viewing player, always true while the fog of war is not shown. The original keeps the previous value when the
    /// overlay is on but there is no viewing player; the remake answers true there.
    /// <para>
    /// [TODO] S 006c57b0: the original reads the settler's logic cell (<c>settlerLogic +cellX</c>); the goods layer has no
    /// logic view, so it takes the cell under the figure's latest sampled position until the settler feed hands the cell
    /// over with <c>Attach</c> / <c>SetOverridden</c>.
    /// </para>
    /// </summary>
    bool ExploredAt(long character)
    {
        if (renderer?.Layer<FogOfWar.FogOfWarLayer>() is not { } fog || map is null) return true;
        if (Characters?.Get(character) is not { } c) return true;
        var p = c.Current.Position;
        return map.Geometry.CellAt(p.X, p.Z) is not { } cell || fog.ShowsCell(cell.X, cell.Y);
    }

    /// <summary>
    /// The character went away (the figure's destructor): its attached item goes with it.
    /// </summary>
    public void Detach(long character) => Destroy(AttachedItemId(character));

    /// <summary>
    /// The attached item of a character, null for none.
    /// </summary>
    public ItemRecord? AttachedOf(long character) => records.GetValueOrDefault(AttachedItemId(character));
}
