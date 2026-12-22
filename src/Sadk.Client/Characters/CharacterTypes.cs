using Godot;
using Sadk.Engine;

namespace Core.Game.Rendering.Characters;

/// <summary>
/// The character families core.game draws, each from one of the original's descriptor documents (docs/remake/renderer.md
/// §5.1), each drawn by its class (<see cref="CharacterFamilies"/>); a mod adds a family of its own there.
/// </summary>
[ModApi(Since = "0.4")]
public static class CharacterFamily
{
    /// <summary>
    /// Settlers and soldiers: <c>character/settler_config.xml &lt;Character&gt;</c> by name, <c>&lt;tribe&gt;_&lt;character&gt;</c>
    /// (<c>Bavarian_Woodcutter</c>); skeleton from <c>&lt;Models&gt;</c>, animations from <c>settler_animations.xml</c>.
    /// </summary>
    public const string Settler = "settler";

    /// <summary>
    /// The transport ox (the active <c>&lt;Donkey&gt;</c> of <c>settler_config.xml</c>); its type is empty.
    /// </summary>
    public const string Ox = "ox";

    /// <summary>
    /// Animals: <c>settings/animals.xml</c> by element name (<c>Deer</c>).
    /// </summary>
    public const string Animal = "animal";

    /// <summary>
    /// Ships: <c>settings/ships.xml &lt;Ship&gt;</c> by tribe (<c>Bavarian</c>).
    /// </summary>
    public const string Ship = "ship";
}

/// <summary>
/// What a character is (the payload of the simulation's <c>EntityAdded</c> for a settler, animal, ship or ox, as the
/// presentation adapter maps it): its family (<see cref="CharacterFamily"/>), its type within the family (see there), the
/// owning player's colour index (0..7 in the player colour table, <c>scripts/menu.cfg</c>; -1 for none, drawn white as the
/// original's other fallbacks), and the owner's tribe for the per-tribe animation tables (<see cref="TribeId"/>: the tribe's
/// original id; null leaves those tables out).
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record CharacterSpec(string Family, string Type, int Owner = -1, int? TribeId = null)
{
    /// <summary>
    /// The settler's profession name for the animation tables (table B, animation-models.md §3.9), when it is not its
    /// family's (null: <see cref="CharacterClass.ProfessionOf"/> of the type, a settler type's part after the tribe,
    /// <c>Woodcutter</c> of <c>Bavarian_Woodcutter</c>; <see cref="CharacterRecord.Profession"/> holds the one in use).
    /// </summary>
    public string? Profession { get; init; }

    /// <summary>
    /// Whether the character's height follows the ground each frame, when it is not its family's (null:
    /// <see cref="CharacterClass.FollowsGround"/>; the original snaps settlers and animals to the terrain after
    /// interpolating, rendering.md §3.10, ships keep the height of their samples; <see cref="CharacterRecord.FollowsGround"/>
    /// holds the one in use).
    /// </summary>
    public bool? FollowGround { get; init; }
}

/// <summary>
/// A motion sample (docs/remake/sim-boundary.md §6.2, after the presentation turned the logic values into world values):
/// the position in Godot's world and the heading, the original's yaw (a Direct3D <c>RotationY</c> angle in radians, which is
/// a Godot turn by its negative about +y), and the sideways offset from the walked line (<c>CharacterMovement</c>'s lateral
/// offset, <see cref="CharacterEvasion"/>): the figure is drawn that far along its own +x, the original's <c>worldMatrix · UnitX</c>,
/// which is to the right of its heading (<c>CharacterMovement::Update</c> S 006c57b0); 0 for every figure that does not evade.
/// The height offset is added to the drawn height after the figure was put on the ground: the death sink of a settler
/// (<c>CharacterMovement +0x120</c>, written by <c>CharacterSettler::Update</c> S 006c7640, added after the terrain snap in
/// S 006c57b0) or of an animal (<c>Animal +0xd8</c>, <c>Animal::UpdateTransform</c> S 006ce610); 0 otherwise.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public readonly record struct CharacterPose(Vector3 Position, float Heading, float Lateral = 0, float Height = 0)
{
    /// <summary>
    /// The figure's own +x for a heading, in Godot's world: the original's <c>RotationY(yaw) · UnitX</c> = (cos, 0, −sin) in
    /// Direct3D (<c>Matrix44::SetRotationY</c> S 004efa20, <c>TransformNormalInPlace</c> S 004ef940), z negated.
    /// </summary>
    public static Vector3 Side(float heading) => new(MathF.Cos(heading), 0f, MathF.Sin(heading));

    /// <summary>
    /// The figure's forward for a heading, in Godot's world: the original's <c>RotationY(yaw) · UnitZ</c> = (sin, 0, cos) in
    /// Direct3D (<c>CharacterMovement::UpdateFacing</c> S 006c48c0, <c>CharacterMovement +0xec</c>), z negated.
    /// </summary>
    public static Vector3 Forward(float heading) => new(MathF.Sin(heading), 0f, -MathF.Cos(heading));

    /// <summary>
    /// Where the figure is drawn: the position moved sideways by the lateral offset and raised by the height offset.
    /// </summary>
    public Vector3 Drawn => (Lateral == 0f ? Position : Position + Side(Heading) * Lateral) + new Vector3(0f, Height, 0f);

    /// <summary>
    /// The heading that faces from one point toward another (the original turns its figures toward the direction of their
    /// step): the Direct3D yaw whose forward (+z, Godot's -z) points along the move.
    /// </summary>
    public static float HeadingTowards(Vector3 from, Vector3 to)
    {
        float dx = to.X - from.X, dz = -(to.Z - from.Z);       // Godot to Direct3D: z negated
        return MathF.Atan2(dx, dz);
    }

    /// <summary>
    /// The pose between two samples: the position on the straight line, the heading on the shorter arc, the lateral offset
    /// and the height offset linearly (the original interpolates them over the tick as it does the position,
    /// <c>CharacterMovement::Update</c> S 006c57b0: <c>lateralPrev</c> +0x110 to <c>lateralCur</c> +0x114, <c>heightPrev</c>
    /// +0x124 to <c>heightCur</c> +0x128, 10 per second from the constructor S 006c5540; the animal's sink pair +0xdc/+0xe0 in
    /// <c>Animal::UpdateTransform</c> S 006ce610).
    /// </summary>
    public static CharacterPose Lerp(CharacterPose a, CharacterPose b, float t) =>
        new(a.Position.Lerp(b.Position, t), a.Heading + Mathf.AngleDifference(a.Heading, b.Heading) * t,
            a.Lateral + (b.Lateral - a.Lateral) * t, a.Height + (b.Height - a.Height) * t);
}

/// <summary>
/// A clip to play (animation-models.md §3.9): its name in the character's animation set (<c>Walk</c>, <c>WalkWood</c>,
/// <c>WorkLoop0Forester</c>, an animal's <c>Stand1</c>, a ship's <c>idle</c>), the simulation time it starts at in ticks
/// (fractions allowed), whether it plays once and holds its last key (the original's <c>maxLoops = 1</c>; looping
/// otherwise), and the speed factor of its slot (1; the soldiers' adapted speed, settlers-jobs.md §2.3).
/// </summary>
public readonly record struct ClipRequest(string Clip, double StartTick, bool Once, float Speed = 1);

/// <summary>
/// The simulation's clock as the renderer reads it each frame (docs/remake/sim-boundary.md §4.1): the last executed tick,
/// the fraction <see cref="Alpha"/> toward it (<c>SimClock.Alpha</c>; the picture is one tick behind: between the samples
/// of <c>Tick - 1</c> and <c>Tick</c>) and the tick interval in simulation seconds.
/// </summary>
public readonly record struct CharacterClock(int Tick, float Alpha, double TickInterval)
{
    /// <summary>
    /// The simulation time the picture shows, in ticks.
    /// </summary>
    public double PictureTick => Tick - 1 + Alpha;
}

/// <summary>
/// The open registry of character families (renderer.md §1 item 13, mods.md §14.5, mod-api.md api-35): a family name maps to
/// its render class (<see cref="CharacterClass"/>), which turns a type of that family into a visual and says how the
/// renderer and the interface treat the family's figures. core.game registers its four (<see cref="CharacterFamily"/>: the
/// <c>CoreGame…Class</c> classes); a mod registers its own, or replaces one by its name, in its <c>OnLoad</c>: when the mod
/// goes, the class it replaced is back.
/// <code><![CDATA[
/// sealed class DragonClass : CharacterClass
/// {
///     public override CharacterVisual? Resolve(CharacterLibrary library, string type) => Dragons.Visual(library, type);
///     public override bool FollowsGround => false;
/// }
/// ctx.Register(CharacterFamilies.Registry, "mymod.dragon", new DragonClass());
/// ]]></code>
/// </summary>
[ModApi(Since = "0.4")]
public static class CharacterFamilies
{
    /// <summary>
    /// The render classes by family name.
    /// </summary>
    public static readonly Sadk.Engine.Mods.RegistryKey<CharacterClass> Registry = new("core.game.characterFamilies", Sadk.Engine.Mods.RegistryTie.Registration);

    /// <summary>
    /// The class of a family in the current scope, or null.
    /// </summary>
    public static CharacterClass? ClassOf(string family) => Registry.Current.TryGet(family, out var c) ? c : null;

    /// <summary>
    /// The registered family names.
    /// </summary>
    public static IReadOnlyList<string> Names => Registry.Current.Names;
}

/// <summary>
/// How a family's figures are picked in the world (<see cref="CharacterClass.Pick"/>).
/// </summary>
[ModApi(Since = "0.4")]
public enum CharacterPick
{
    /// <summary>
    /// Not picked (the original's animals: its character manager holds no animals, <c>CCharacterMgr::PickCharacterByRay</c>
    /// S 00692fc0).
    /// </summary>
    None,

    /// <summary>
    /// By the sphere of its first mesh's bind pose (<c>CCharacterMgr::PickCharacterByRay</c> S 00692fc0: settlers and pack
    /// animals), its radius × 0.8 × the class's <see cref="CharacterClass.RadiusShare"/>.
    /// </summary>
    Sphere,

    /// <summary>
    /// By its bounding sphere and model (<c>ShipMgr::PickShip</c> S 00697db0: ships), the nearest one hit.
    /// </summary>
    Hull,
}

/// <summary>
/// A family's render class (<see cref="CharacterFamilies"/>): the visual of a type of the family and the data flags by which
/// the renderer and the interface treat its figures, so no code branches on a family's name. The defaults are a figure on
/// the ground, not picked, without a profession, at its mesh's full radius.
/// </summary>
[ModApi(Since = "0.4")]
public abstract class CharacterClass
{
    /// <summary>
    /// The visual of a type of the family, or null when it cannot be drawn (reported through
    /// <see cref="CharacterLibrary.Report"/>); asked once per type and map.
    /// </summary>
    public abstract CharacterVisual? Resolve(CharacterLibrary library, string type);

    /// <summary>
    /// Whether a figure's height follows the ground each frame (true: the original snaps settlers and animals to the terrain
    /// after interpolating, rendering.md §3.10); false keeps the height of its samples (ships).
    /// </summary>
    public virtual bool FollowsGround => true;

    /// <summary>
    /// The profession of a type for the animation tables (table B, animation-models.md §3.9), or null.
    /// </summary>
    public virtual string? ProfessionOf(string type) => null;

    /// <summary>
    /// How the world picks a figure (<see cref="CharacterPick"/>; none by default).
    /// </summary>
    public virtual CharacterPick Pick => CharacterPick.None;

    /// <summary>
    /// The share of its first mesh's bounding radius a figure counts with when it is picked by its sphere and when it evades
    /// (1; the pack animal's 0.66, <c>CharacterCarrier::IsDonkey</c> S 006c8d60 with the double at S 007f98e8).
    /// </summary>
    public virtual double RadiusShare => 1.0;

    /// <summary>
    /// The types a match of the given tribes draws, made before it starts (<see cref="CharacterLayer.Prepare"/>); none by
    /// default (a type is then made when its first figure comes).
    /// </summary>
    public virtual IEnumerable<string> Prepared(CharacterLibrary library, IEnumerable<Sadk.Engine.Registry.RegistryEntry> tribes,
        Sadk.Engine.Registry.Registry? registry) => [];
}

/// <summary>
/// The base game's settlers and soldiers (<see cref="CharacterFamily.Settler"/>): <c>settler_config.xml</c>'s
/// <c>&lt;Character&gt;</c> of the type's name, picked by their sphere, with the profession after the tribe in the type
/// (<c>Woodcutter</c> of <c>Bavarian_Woodcutter</c>).
/// </summary>
[ModApi(Since = "0.4")]
public class CoreGameSettlerClass : CharacterClass
{
    public override CharacterVisual? Resolve(CharacterLibrary library, string type) => library.ResolveSettler(type);

    public override string? ProfessionOf(string type) => type.IndexOf('_') is int i and > 0 ? type[(i + 1)..] : null;

    public override CharacterPick Pick => CharacterPick.Sphere;

    /// <summary>
    /// Every settler the tribes draw: their goods' and jobs' settlers, and every other good with a settler type that
    /// <c>settler_config.xml</c> has a character for under the tribe's name (the carriers, builders and every building's
    /// worker are in neither list).
    /// </summary>
    public override IEnumerable<string> Prepared(CharacterLibrary library, IEnumerable<Sadk.Engine.Registry.RegistryEntry> tribes,
        Sadk.Engine.Registry.Registry? registry)
    {
        foreach (var t in tribes)
        {
            if (t.Definition is not Sadk.Engine.Content.TribeDef tribe) continue;
            foreach (var r in tribe.Goods.Concat(tribe.Jobs))
                if (r.Entry?.Definition is Sadk.Engine.Content.GoodDef { SettlerType: not Sadk.Engine.Content.SettlerType.None } good
                    && SettlerFeed.SpecOf(good, t, 0) is { Family: CharacterFamily.Settler } spec)
                    yield return spec.Type;
            if (registry is null || !registry.TryGetKind(Sadk.Engine.Content.BaseKinds.Good, out _)) continue;
            foreach (var e in registry.Entries(Sadk.Engine.Content.BaseKinds.Good))
                if (e.Definition is Sadk.Engine.Content.GoodDef { SettlerType: not Sadk.Engine.Content.SettlerType.None } good
                    && SettlerFeed.SpecOf(good, t, 0) is { Family: CharacterFamily.Settler } spec && library.Settings.Settler(spec.Type) is not null)
                    yield return spec.Type;
        }
    }
}

/// <summary>
/// The base game's pack animal (<see cref="CharacterFamily.Ox"/>): the active <c>&lt;Donkey&gt;</c> of
/// <c>settler_config.xml</c>, picked by its sphere at 0.66 of its radius.
/// </summary>
[ModApi(Since = "0.4")]
public class CoreGameOxClass : CharacterClass
{
    /// <summary>
    /// The pack animal's share of its radius (the double at S 007f98e8).
    /// </summary>
    public const double Share = 0.66;

    public override CharacterVisual? Resolve(CharacterLibrary library, string type) => library.ResolveOx();

    public override CharacterPick Pick => CharacterPick.Sphere;

    public override double RadiusShare => Share;

    /// <summary>
    /// Its one type (empty) when a tribe is in the match.
    /// </summary>
    public override IEnumerable<string> Prepared(CharacterLibrary library, IEnumerable<Sadk.Engine.Registry.RegistryEntry> tribes,
        Sadk.Engine.Registry.Registry? registry)
    {
        if (tribes.Any(t => t.Definition is Sadk.Engine.Content.TribeDef)) yield return "";
    }
}

/// <summary>
/// The base game's animals (<see cref="CharacterFamily.Animal"/>): <c>animals.xml</c> by element name; not picked.
/// </summary>
[ModApi(Since = "0.4")]
public class CoreGameAnimalClass : CharacterClass
{
    public override CharacterVisual? Resolve(CharacterLibrary library, string type) => library.ResolveAnimal(type);

    /// <summary>
    /// Every animal type of the registry, by its <c>gfxName</c>.
    /// </summary>
    public override IEnumerable<string> Prepared(CharacterLibrary library, IEnumerable<Sadk.Engine.Registry.RegistryEntry> tribes,
        Sadk.Engine.Registry.Registry? registry)
    {
        if (registry is null || !registry.TryGetKind(Sadk.Engine.Content.BaseKinds.Animal, out _)) yield break;
        foreach (var e in registry.Entries(Sadk.Engine.Content.BaseKinds.Animal))
            if (e.Definition is Sadk.Engine.Content.AnimalDef animal) yield return animal.GfxName;
    }
}

/// <summary>
/// The base game's ships (<see cref="CharacterFamily.Ship"/>): <c>ships.xml</c> by tribe; they keep the height of their
/// samples and are picked by their hull.
/// </summary>
[ModApi(Since = "0.4")]
public class CoreGameShipClass : CharacterClass
{
    public override CharacterVisual? Resolve(CharacterLibrary library, string type) => library.ResolveShip(type);

    public override bool FollowsGround => false;

    public override CharacterPick Pick => CharacterPick.Hull;

    /// <summary>
    /// The ship of each tribe in the match.
    /// </summary>
    public override IEnumerable<string> Prepared(CharacterLibrary library, IEnumerable<Sadk.Engine.Registry.RegistryEntry> tribes,
        Sadk.Engine.Registry.Registry? registry)
    {
        foreach (var t in tribes)
            if (t.Definition is Sadk.Engine.Content.TribeDef tribe) yield return tribe.Name;
    }
}
