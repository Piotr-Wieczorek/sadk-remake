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
    /// transform when the skeleton lacks it, as <c>UpdateAttachedItem</c> S 006c7760 then does), drawn each frame at
    /// <c>bone × figure</c> while the figure is drawn (the original: shown while the figure is visible and its movement's
    /// byte <c>+0x04</c> is set [inferred: the figure is in the world]). False when there is no map or the character has one.
    /// <para>
    /// [TODO] S 006c7850: the item record's byte <c>+0x58</c> is set to 1 (meaning not read); the animated flag
    /// (<c>ItemMgr::HasAnimatedType</c>) is not kept: the shipped <c>&lt;AnimatedItems&gt;</c> hold only a comment.
    /// </para>
    /// </summary>
    public bool Attach(long character, string good)
    {
        long id = AttachedItemId(character);
        if (!Create(id, good)) return false;
        var r = records[id];
        r.Character = character;
        r.Bone = Characters?.Get(character)?.Visual?.Link is { } link ? Characters.BoneIndex(character, link) : -1;
        moving.Add(r);
        Refresh(r);
        return true;
    }

    /// <summary>
    /// <c>CharacterSettler::SetOverrideItem</c> S 006c7460 for the attached item: hidden while an item is handed to the
    /// character (a carried package), shown again when the hands are empty.
    /// </summary>
    public void SetOverridden(long character, bool overridden)
    {
        if (!records.TryGetValue(AttachedItemId(character), out var r) || r.Overridden == overridden) return;
        r.Overridden = overridden;
        Refresh(r);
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
