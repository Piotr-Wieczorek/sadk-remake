using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// Where the characters are drawn, for what the other layers and the scene's effects put on them (docs/remake/renderer.md
/// §2.2, §9, §14): the goods they carry, the movies on a healed soldier or a sinking ship, a strike's effect. core.game's
/// <see cref="CharacterLayer"/> serves it; a layer resolves it from <see cref="WorldRenderer.Services"/> when it is shown, the
/// interface (the picks, the selection ring, the ship box's picture) when it reads.
/// </summary>
[ModApi]
public interface ICharacterPlaces
{
    /// <summary>
    /// The index of a bone of a character's skeleton by name, or -1 (no such character, no visual, no such bone).
    /// </summary>
    int BoneIndex(long id, string bone);

    /// <summary>
    /// The bone a character carries its goods on (the index of its visual's link, -1 when the skeleton has no such bone), or
    /// null when there is no such character, no visual or no link.
    /// </summary>
    int? LinkBone(long id);

    /// <summary>
    /// Where an attachment on a character's bone is drawn this frame (-1: the character's own transform); false when the
    /// character is not drawn, so its attachment is not drawn either.
    /// </summary>
    bool TryAttachment(long id, int bone, out Transform3D world);

    /// <summary>
    /// Whether a character is drawn this frame.
    /// </summary>
    bool IsDrawn(long id);

    /// <summary>
    /// Whether a character stands on a cell the viewing player has explored (<see cref="CharacterRecord.Explored"/>); true
    /// for a character the layer does not know.
    /// </summary>
    bool IsExplored(long id);

    /// <summary>
    /// A character's position as last sampled, or null when there is no such character.
    /// </summary>
    Vector3? Position(long id);

    /// <summary>
    /// Where the top of a character's posed box is (what an overlay over a soldier stands on); false when there is no such
    /// character or it has no visual.
    /// </summary>
    bool TryTop(long id, out Vector3 top);

    /// <summary>
    /// A character's render record (its visual, transform, drawn state), or null when there is no such character: what the
    /// interface's picks test (a ship's hull, a settler's sphere).
    /// </summary>
    CharacterRecord? Get(long id);

    /// <summary>
    /// The characters' render records, settlers, animals and ships.
    /// </summary>
    IEnumerable<CharacterRecord> Records { get; }
}
