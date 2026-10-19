using Godot;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The proxy node of one character (docs/remake/renderer.md §4.6): a plain <c>Node3D</c> under the character layer's root,
/// named after its entity, at its interpolated transform while it is drawn. It draws nothing — the character's slots are
/// in its batches — and shows in the remote inspector what the renderer holds about it. Made and freed with the character;
/// it keeps no state of its own.
/// </summary>
public sealed partial class CharacterNode : Node3D
{
    /// <summary>
    /// The simulation entity.
    /// </summary>
    [Export] public long Entity { get; set; }

    /// <summary>
    /// The family (<c>settler</c>, <c>ox</c>, <c>animal</c>, <c>ship</c>) and the type within it.
    /// </summary>
    [Export] public string Family { get; set; } = "";

    [Export] public string Type { get; set; } = "";

    /// <summary>
    /// The owning player's colour index (-1 none).
    /// </summary>
    [Export] public int Player { get; set; }

    /// <summary>
    /// The render kind of its look (<c>character.settler</c>, ...) and the look's key (meshes and textures).
    /// </summary>
    [Export] public string Kind { get; set; } = "";

    [Export] public string Look { get; set; } = "";

    /// <summary>
    /// The clip playing (its name in the animation set; empty: the rest pose), whether it plays once, its start in ticks.
    /// </summary>
    [Export] public string Clip { get; set; } = "";

    [Export] public bool Once { get; set; }

    [Export] public double ClipStartTick { get; set; }

    /// <summary>
    /// The level of detail drawn and the region it is batched in.
    /// </summary>
    [Export] public int Level { get; set; }

    [Export] public Vector2I Region { get; set; }

    /// <summary>
    /// The palette's block in the atlas (-1, -1: none).
    /// </summary>
    [Export] public Vector2I Palette { get; set; } = new(-1, -1);

    /// <summary>
    /// Whether its notifier reports it in view, and whether it holds slots (drawn).
    /// </summary>
    [Export] public bool InView { get; set; }

    [Export] public bool Drawn { get; set; }

    /// <summary>
    /// What its logic says about being drawn (<c>CCharacter::IsInFrustum</c> S 00690f80 without the view test): its cell
    /// explored, inside its building, aboard a ship, and the result.
    /// </summary>
    [Export] public bool Explored { get; set; } = true;

    [Export] public bool Inside { get; set; }

    [Export] public bool Aboard { get; set; }

    [Export] public bool LogicVisible { get; set; } = true;

    /// <summary>
    /// The tick of its last motion sample.
    /// </summary>
    [Export] public int SampleTick { get; set; }
}
