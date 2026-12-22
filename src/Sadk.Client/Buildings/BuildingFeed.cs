using Sadk.Engine;
using Godot;
using Sadk.Formats.Map;

namespace Core.Game.Rendering.Buildings;

/// <summary>
/// What feeds the building layer (docs/remake/renderer.md §13): the simulation's adapter once matches run (its
/// <c>EntityAdded</c> / <c>EntityRemoved</c> events and the construction, hit point and military views of each tick,
/// sim-boundary.md §5, §6), the building gallery now, a map editor later. The layer connects to a source when it shows a
/// map (<see cref="BuildingLayer.AddSource"/>); the source hands the sink every building it has, then every change as it
/// happens, until the connection is disposed.
/// <code><![CDATA[
/// var added = layer.AddSource(mySource);   // before or after the map is shown; added.Dispose() takes it away
/// // in the source:
/// public IDisposable Connect(IBuildingSink sink)
/// {
///     foreach (var b in buildings) sink.Add(b.Spawn);
///     this.sink = sink;               // then sink.Update(...), sink.Remove(...), sink.Door(...) per tick
///     return new Connection(this);
/// }
/// ]]></code>
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IBuildingSource
{
    /// <summary>
    /// Hands the sink every building and remains entity the source has, and keeps feeding it until the result is
    /// disposed.
    /// </summary>
    IDisposable Connect(IBuildingSink sink);
}

/// <summary>
/// The building layer's input, in the simulation's terms only: identities, registry keys, cells and the logic values of
/// a tick. Everything about the picture (models, LOD parts, the cut, the colour slot, interpolation within a tick, the
/// demolition sink, clips) is the layer's. Calls are made on the main thread, in event order; a call for an id the layer
/// does not know returns false and changes nothing.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public interface IBuildingSink
{
    /// <summary>
    /// A building appeared (<c>EntityAdded</c> of a building, placed, loaded or after an upgrade's completion). False when
    /// the id is taken or the type has no visual descriptor (reported once per type).
    /// </summary>
    bool Add(BuildingSpawn spawn);

    /// <summary>
    /// A remains entity (a ruin) appeared (<c>BuildingRenderer::AddRuin</c> S 006a19b0): drawn with its
    /// <c>&lt;tribe&gt;_&lt;gfx name&gt;</c> descriptor as the original's frame pass draws ruins (rendering.md §3.9), with the
    /// ground decal of the dead building's descriptor.
    /// </summary>
    bool AddRemains(RemainsSpawn spawn);

    /// <summary>
    /// A building's state of the tick just run. Call it every tick in which the state changed, and every tick while
    /// it is under construction or upgrading (the original writes the progress every tick and interpolates from the
    /// previous tick's value to this one over the next tick).
    /// </summary>
    bool Update(long id, BuildingState state);

    /// <summary>
    /// A building or remains entity was removed (<c>EntityRemoved</c>). <see cref="BuildingExit.Demolish"/> when the
    /// original's <c>LeavesRemains</c> holds: the layer runs the demolition and frees the building afterwards.
    /// </summary>
    bool Remove(long id, BuildingExit exit);

    /// <summary>
    /// A settler passed the building's entrance (beyond its <c>enterDistance</c> going in or <c>leaveDistance</c> going
    /// out, or a worker's work clip has a slot override): the door opens, and closes 0.6 s after the last such call
    /// (<c>Building::TriggerWorkCycle</c> S 006aa640).
    /// </summary>
    bool Door(long id);

    /// <summary>
    /// The worker works at its workplace (<c>Building::PlayOneShotAnimation</c> S 006aa6f0): the <c>Working</c> clip
    /// starts <paramref name="offset"/> seconds into it at <paramref name="speed"/> unless it runs already, and stops
    /// <paramref name="duration"/> seconds from now.
    /// </summary>
    bool Work(long id, float duration, float offset = 0, float speed = 1);
}

/// <summary>
/// A new building.
/// </summary>
/// <param name="Id">the simulation's entity id (the original's 64-bit unique id)</param>
/// <param name="Type">the registry key of its <c>BuildingDef</c> (kind <c>building</c>)</param>
/// <param name="Tribe">the registry key of its owner's <c>TribeDef</c> (kind <c>tribe</c>)</param>
/// <param name="Owner">the owning player's slot, -1 for none</param>
/// <param name="OwnerColour">the owner's player colour (<c>Player::GetColorEntry</c>): the military flag's cloth</param>
/// <param name="Cell">the building's cell; it stands at the cell's centre vertex (<c>TerrainGrid::CellToWorldPos</c>
/// S 00687790)</param>
/// <param name="State">its state at the time it appears</param>
/// <param name="Heading">its turn in degrees about the vertical (the original's <c>RotationY</c>); null for the
/// descriptor's <c>heading</c></param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record BuildingSpawn(long Id, string Type, string Tribe, int Owner, Color OwnerColour, Cell Cell, BuildingState State,
    float? Heading = null);

/// <summary>
/// A new remains entity (a ruin).
/// </summary>
/// <param name="Id">the simulation's entity id</param>
/// <param name="Remains">the registry key of its <c>RemainsDef</c> (kind <c>remains</c>)</param>
/// <param name="Tribe">the registry key of the tribe whose ruin it is</param>
/// <param name="Cell">its cell</param>
/// <param name="Heading">its turn in degrees; null for the descriptor's <c>heading</c></param>
/// <param name="Building">the registry key of the <c>BuildingDef</c> of the building that left them (the remains object's
/// <c>+0x08</c>): the ruin lays the ground decal of that type's <c>&lt;tribe&gt;_&lt;gfx name&gt;</c> descriptor
/// (<c>S2CG::Ruin::ctor</c> S 006d4e00: its mesh's <c>GROUND</c>); null for none</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record RemainsSpawn(long Id, string Remains, string Tribe, Cell Cell, float? Heading = null, string? Building = null);

/// <summary>
/// A building's logic state in one tick (rendering.md §3.9, village-buildings.md §2): the two construction phases as
/// done fractions, an upgrade, hit points, the military flag and the selection. The defaults are a finished building
/// at full health without a flag.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record BuildingState
{
    /// <summary>
    /// A finished building.
    /// </summary>
    public static BuildingState Finished { get; } = new();

    /// <summary>
    /// A site just placed: nothing built (stage 0, no frame, no house; only the ground decal).
    /// </summary>
    public static BuildingState Placed { get; } = new() { Frame = 0, Build = 0 };

    /// <summary>
    /// <c>1 − construction.remainingB</c>: the frame phase done (the <c>frameCost</c> list), 0 to 1.
    /// </summary>
    public float Frame { get; init; } = 1;

    /// <summary>
    /// <c>1 − construction.remainingA</c>: the main phase done (the <c>cost</c> list), 0 to 1.
    /// </summary>
    public float Build { get; init; } = 1;

    /// <summary>
    /// The upgrade under way, or null.
    /// </summary>
    public BuildingUpgrade? Upgrade { get; init; }

    /// <summary>
    /// <c>Hitpoints::GetRatio</c>: 1 intact, 0 destroyed; the fire level follows it.
    /// </summary>
    public float Health { get; init; } = 1;

    /// <summary>
    /// The building's military flag, or null when <c>Military::HasMilitaryFlag</c> S 0055fd00 does not hold.
    /// </summary>
    public MilitaryFlagState? Flag { get; init; }

    /// <summary>
    /// Whether the local player has the building selected (the selection marker is the overlays' business,
    /// renderer.md §15.3; the layer shows it on the building's node).
    /// </summary>
    public bool Selected { get; init; }

    /// <summary>
    /// Whether either construction phase still has work (village-buildings.md §2: under construction;
    /// <c>Building::Update</c> S 006abcf0: <c>remainingA &gt; 0 || remainingB &gt; 0</c>). Without an explicit value it is
    /// <c>Frame &lt; 1 || Build &lt; 1</c>; <see cref="FromRemaining(float, float)"/> sets it where <c>1 − r</c> rounds to 1 although
    /// <c>r &gt; 0</c>.
    /// </summary>
    public bool UnderConstruction
    {
        get => constructing ?? (Frame < 1 || Build < 1);
        init => constructing = value;
    }

    readonly bool? constructing;

    /// <summary>
    /// A catapult's shot runs: the logic catapult's fire stamp (<c>+0x18</c>) is above 0 (<c>CatapultBuilding::Update</c>
    /// S 006d6000 plays the shot's sound when it turns true).
    /// </summary>
    public bool CatapultFiring { get; init; }

    /// <summary>
    /// The construction phases from the simulation's remaining fractions (the construction site's <c>RemainingA</c>,
    /// the main phase, and <c>RemainingB</c>, the frame phase; both 1 at the start, 0 when done):
    /// <code><![CDATA[
    /// var state = BuildingState.FromRemaining(site.RemainingA, site.RemainingB) with { Health = ratio };
    /// ]]></code>
    /// </summary>
    /// <remarks>
    /// The original tests the remaining values themselves (<c>Building::Update</c> S 006abcf0, <c>Building::ctor</c>
    /// S 006ac810), and in float32 <c>1 − r</c> is exactly 1 for <c>0 &lt; r &lt; 2⁻²⁵</c>: such a site is still under
    /// construction (its frame stands, its building is drawn cut at <c>p = 1</c>), so the flag is kept explicitly then.
    /// </remarks>
    public static BuildingState FromRemaining(float remainingA, float remainingB) => FromRemaining(remainingA, remainingB, Finished);

    /// <summary>
    /// The construction phases from the simulation's remaining fractions (<see cref="FromRemaining(float, float)"/>) with the
    /// health, the flag and the catapult's shot of <paramref name="from"/>: a construction step's new state, made as one
    /// object (a construction step changes it at every tick of every site).
    /// </summary>
    public static BuildingState FromRemaining(float remainingA, float remainingB, BuildingState from)
    {
        float frame = 1 - Math.Clamp(remainingB, 0, 1), build = 1 - Math.Clamp(remainingA, 0, 1);
        bool constructing = remainingA > 0 || remainingB > 0;
        // the flag is kept explicitly only where it differs from what the phases say
        return (frame < 1 || build < 1) == constructing
            ? new BuildingState { Frame = frame, Build = build, Health = from.Health, Flag = from.Flag, CatapultFiring = from.CatapultFiring }
            : new BuildingState
            {
                Frame = frame, Build = build, Health = from.Health, Flag = from.Flag, CatapultFiring = from.CatapultFiring,
                UnderConstruction = constructing,
            };
    }
}

/// <summary>
/// An upgrade under way (<c>UpgradeStarted</c> until <c>UpgradeCancelled</c> or the completion, which is a removal
/// with <see cref="BuildingExit.Vanish"/> and an addition of the target type).
/// </summary>
/// <param name="Target">the registry key of the target <c>BuildingDef</c></param>
/// <param name="Frame"><c>1 − remainingB</c> of the upgrade's construction</param>
/// <param name="Build"><c>1 − remainingA</c> of the upgrade's construction</param>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record BuildingUpgrade(string Target, float Frame, float Build);

/// <summary>
/// What the military flag shows (<c>CMilitaryFlagRenderer::DrawFlags</c> S 006d2820, rendering.md §3.9).
/// </summary>
/// <param name="Active">the building is occupied and its territory component active (else the inactive flag)</param>
/// <param name="Soldiers"><c>Military::GetFlagSoldierCount</c> S 0055fd40: soldiers present (capped at 10 by the mesh
/// choice)</param>
/// <param name="SoldierKind">the soldier kind the building wants (<c>Military +0x68</c>: the base game's 0 sword, 1 bow, a mod's
/// further kinds; mod API decision 5), whose flag it shows (<see cref="BuildingLooks.FlagKind"/>)</param>
/// <param name="Military">a military building: the texture follows <paramref name="Zone"/></param>
/// <param name="Zone"><c>Military::GetProximityZoneA</c> S 0055fbb0: 0, 1 or 2, -1 while the territory component is
/// inactive</param>
[ModApi]
public sealed record MilitaryFlagState(bool Active, int Soldiers, int SoldierKind, bool Military, int Zone);

/// <summary>
/// How a building leaves.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public enum BuildingExit
{
    /// <summary>
    /// Gone at once: destroyed outright, or the removal half of a type change (an upgrade's completion, whose
    /// addition follows in the same tick and takes the same colour slot).
    /// </summary>
    Vanish,

    /// <summary>
    /// The original's demolition (<c>LeavesRemains</c>, S 006ab840): the decal and the material pile go, the building
    /// sinks into the ground over about three seconds, then it is freed.
    /// </summary>
    Demolish,
}
