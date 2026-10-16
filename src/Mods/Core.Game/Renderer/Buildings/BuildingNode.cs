using Godot;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// One building's node (docs/remake/renderer.md §4.6, §13): at the building's place and turn, named after its entity,
/// holding what draws it — the type's skeleton with the LOD parts on it, the construction frame, the ground decal, the
/// military flag at its bone, the door and work clip players and the visibility notifier that switches them — and showing
/// its state in the remote inspector. The building layer makes, changes and frees it from the source's calls; it keeps no
/// state the layer does not give it.
/// </summary>
public sealed partial class BuildingNode : Node3D
{
    /// <summary>
    /// The skeleton node's name: the clips' tracks are <c>Skeleton:&lt;bone&gt;</c> from the building node.
    /// </summary>
    public const string SkeletonName = "Skeleton";

    /// <summary>
    /// The simulation entity.
    /// </summary>
    [Export] public long Entity { get; set; }

    /// <summary>
    /// The registry key of the building type (or of the remains type for a ruin).
    /// </summary>
    [Export] public string Type { get; set; } = "";

    /// <summary>
    /// The registry key of the tribe.
    /// </summary>
    [Export] public string Tribe { get; set; } = "";

    /// <summary>
    /// The <c>buildings.xml</c> entry drawn (<c>&lt;tribe name&gt;_&lt;gfx name&gt;</c>).
    /// </summary>
    [Export] public string Descriptor { get; set; } = "";

    /// <summary>
    /// The owning player's slot (−1 for none).
    /// </summary>
    [Export] public int OwnerSlot { get; set; } = -1;

    /// <summary>
    /// The owner's player colour (the military flag's cloth).
    /// </summary>
    [Export] public Color OwnerColour { get; set; } = Colors.White;
    [Export] public Vector2I Cell { get; set; }

    /// <summary>
    /// The turn about the vertical in the original's degrees.
    /// </summary>
    [Export] public float Heading { get; set; }

    /// <summary>
    /// <c>1 − remainingB</c> and <c>1 − remainingA</c> of the last tick (of the upgrade while upgrading).
    /// </summary>
    [Export] public float FrameDone { get; set; } = 1;

    /// <inheritdoc cref="FrameDone"/>
    [Export] public float Built { get; set; } = 1;

    /// <summary>
    /// The frame subsets drawn, of <see cref="StageCount"/>.
    /// </summary>
    [Export] public int Stage { get; set; }

    [Export] public int StageCount { get; set; }

    /// <summary>
    /// The cut's height above the base in model space (−1 when the building is drawn whole).
    /// </summary>
    [Export] public float CutHeight { get; set; } = -1;

    /// <summary>
    /// The upgrade's target type, empty when none runs.
    /// </summary>
    [Export] public string UpgradeTarget { get; set; } = "";

    [Export] public float Health { get; set; } = 1;

    /// <summary>
    /// The building's fire points (its type's <c>FIRE_03</c>, <c>FIRE_06</c>, ... bones, else five fallback points) and how
    /// many burn (<see cref="BuildingRules.BurningFires"/>); each burning one runs <c>BuildingFire</c> (renderer.md §16).
    /// </summary>
    [Export] public int FirePoints { get; set; }

    /// <inheritdoc cref="FirePoints"/>
    [Export] public int BurningFires { get; set; }

    [Export] public bool Selected { get; set; }

    /// <summary>
    /// The colour-map variation slot (1-based, <see cref="VariationSlots"/>) and its u offset; 0 for a ruin.
    /// </summary>
    [Export] public int ColourSlot { get; set; }

    /// <inheritdoc cref="ColourSlot"/>
    [Export] public float ColourOffset { get; set; }

    /// <summary>
    /// The military flag's mesh and texture index, −1 when none is shown.
    /// </summary>
    [Export] public int FlagMesh { get; set; } = -1;

    /// <inheritdoc cref="FlagMesh"/>
    [Export] public int FlagTexture { get; set; } = -1;

    /// <summary>
    /// The demolition's progress, −1 while the building stands.
    /// </summary>
    [Export] public float Demolition { get; set; } = -1;

    /// <summary>
    /// Whether the notifier reports the building in view of a camera (the main one or the mirror).
    /// </summary>
    [Export] public bool InView { get; set; } = true;

    /// <summary>
    /// The clip each slot plays (<c>DoorOpen</c>, <c>DoorClose</c>, <c>Working</c>), empty when none.
    /// </summary>
    [Export] public string DoorClip { get; set; } = "";

    /// <inheritdoc cref="DoorClip"/>
    [Export] public string WorkClip { get; set; } = "";

    /// <summary>
    /// The LOD parts' model files, part 0 first.
    /// </summary>
    [Export] public string[] Parts { get; set; } = Array.Empty<string>();

    /// <summary>
    /// A ruin (remains entity) rather than a building.
    /// </summary>
    [Export] public bool Ruin { get; set; }
}
