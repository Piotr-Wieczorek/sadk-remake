using System.Globalization;
using System.Xml.Linq;

namespace Sadk.Formats.Settings;

/// <summary>
/// One child event of an <c>&lt;Animation&gt;</c> (<c>EffectScriptMgr::LoadAnimEvents</c> S 006867d0;
/// animation-models.md §3.12) or of a building's clip: its kind, the element's name (the original knows <c>Sound</c>,
/// <c>Particle</c> and <c>Item</c>; the presentation makes an event of every kind it has an entry for, the remake's own
/// rule), its <c>start</c> and <c>duration</c> on the clip's own time axis (seconds of the file, before
/// <c>globalSpeed</c>), its <c>name</c>, the <c>slot</c> it is bound to and, for particles, an <c>offset</c>; every attribute
/// as written (<see cref="Attributes"/>) for a kind that reads more.
/// </summary>
[Sadk.Engine.ModApi(Since = "0.4")]
public sealed record AnimationEvent(string Kind, float Start, float Duration, string Name, string? Slot, float[]? Offset)
{
    /// <summary>
    /// The element's attributes by name, their values trimmed (empty when the event was made in code).
    /// </summary>
    public IReadOnlyDictionary<string, string> Attributes { get; init; } = NoAttributes;

    static readonly IReadOnlyDictionary<string, string> NoAttributes = new Dictionary<string, string>(0);

    /// <summary>
    /// The attributes of an element as an event carries them (<see cref="Attributes"/>).
    /// </summary>
    public static IReadOnlyDictionary<string, string> AttributesOf(XElement e)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var a in e.Attributes()) map[a.Name.LocalName] = a.Value.Trim();
        return map;
    }
}

/// <summary>
/// One <c>&lt;Animation name filename [tribes]&gt;</c> of an animation set (<c>AnimationSet</c>, animation-models.md §2.13,
/// §6.2): its name, the file, the tribe mask (0 = every tribe; tested only by the per-tribe tables, §3.9) and its events.
/// </summary>
public sealed record CharacterAnimation(string Name, string File, int Tribes, IReadOnlyList<AnimationEvent> Events);

/// <summary>
/// One <c>&lt;Random minDelay maxDelay [item]&gt;</c> group of idle variations (<c>RandomAnimDesc::LoadXml</c> S 006de030,
/// animation-models.md §3.11): the good it belongs to (null: the set's default group), the delays and the animations with
/// their probabilities (1.0 where the attribute is absent, S 006de030).
/// </summary>
public sealed record RandomAnimationGroup(string? Item, float MinDelay, float MaxDelay, IReadOnlyList<(string File, float Probability)> Animations);

/// <summary>
/// The named animations of one character family as a file lists them, in file order (the first record of a name decides,
/// <c>FindAnimIdByName</c> S 006ca790), and its idle variation groups.
/// </summary>
public sealed class AnimationList
{
    readonly Dictionary<string, CharacterAnimation> first = new(StringComparer.Ordinal);

    /// <summary>
    /// Every record, in file order (names may repeat; the first decides).
    /// </summary>
    public List<CharacterAnimation> Animations { get; } = new();

    public List<RandomAnimationGroup> RandomGroups { get; } = new();

    /// <summary>
    /// The first record of a name (exact, case-sensitive), or null.
    /// </summary>
    public CharacterAnimation? Find(string name) => first.GetValueOrDefault(name);

    /// <summary>
    /// The first record of the name <paramref name="prefix"/> followed by <paramref name="suffix"/> (a slot's name and a key,
    /// <c>FindAnimIdByName</c> S 006ca790 with a key), or null: <see cref="Find(string)"/> of the joined name without making it.
    /// </summary>
    public CharacterAnimation? Find(string prefix, string suffix)
    {
        int length = prefix.Length + suffix.Length;
        char[]? rented = null;
        Span<char> name = length <= 256 ? stackalloc char[length] : rented = System.Buffers.ArrayPool<char>.Shared.Rent(length);
        name = name[..length];
        prefix.CopyTo(name);
        suffix.CopyTo(name[prefix.Length..]);
        var found = first.GetAlternateLookup<ReadOnlySpan<char>>().TryGetValue(name, out var a) ? a : null;
        if (rented is not null) System.Buffers.ArrayPool<char>.Shared.Return(rented);
        return found;
    }

    /// <summary>
    /// Every animation file the list names (its records and its idle variations), each once, in order.
    /// </summary>
    public IEnumerable<string> Files =>
        Animations.Select(a => a.File).Concat(RandomGroups.SelectMany(g => g.Animations.Select(a => a.File))).Distinct(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Appends a record (a list made in code, such as a ship's three state animations).
    /// </summary>
    public void Add(CharacterAnimation a)
    {
        Animations.Add(a);
        first.TryAdd(a.Name, a);
    }
}

/// <summary>
/// One <c>&lt;Character&gt;</c> of <c>character\settler_config.xml</c> (<c>CharacterModelDef</c>, S 00694c00; animation-models.md
/// §2.16, §6.1): the meshes of its levels of detail (<c>mesh</c>, <c>mesh1</c> .. <c>mesh3</c>; the list stops at the first one
/// missing), the colour-index texture, the colour map of its palette, the model (skeleton) index and the attach bone.
/// </summary>
public sealed record SettlerGfx(string Name, IReadOnlyList<string> Meshes, string Color, string SlotMap, int Model, string Link);

/// <summary>
/// The active <c>&lt;Donkey&gt;</c> of <c>settler_config.xml</c> (in the shipped data the transport ox; S 00693880): scale,
/// meshes, skeleton, the bone goods hang on, and its own animation list under the settlers' slot names.
/// </summary>
public sealed record DonkeyGfx(float Scale, IReadOnlyList<string> Meshes, string? Model, string Link, AnimationList Animations);

/// <summary>
/// One animal type of <c>settings\animals.xml</c> (<c>AnimalMgr::LoadAnimalTypesFromXml</c> S 0069b7c0; animation-models.md
/// §3.18): the element name, skeleton, mesh, scale and its animations by the animal slot names.
/// </summary>
public sealed record AnimalTypeGfx(string Name, string? Model, string? Mesh, float Scale, AnimationList Animations);

/// <summary>
/// One <c>&lt;Ship&gt;</c> of <c>settings\ships.xml</c> (animation-models.md §3.17): tribe, scale, construction frame, mesh,
/// skeleton and the three state animations (idle, move, sink).
/// </summary>
public sealed record ShipGfx(string Tribe, float Scale, string? Frame, string? Mesh, string? Model, string? Idle, string? Move, string? Sink);

/// <summary>
/// The character documents as the original reads them (animation-models.md §6): <c>character\settler_config.xml</c> (the
/// tunables of <c>&lt;Characters&gt;</c>, the character definitions, the skeleton list and the donkey),
/// <c>character\settler_animations.xml</c>, <c>settings\animals.xml</c> and <c>settings\ships.xml</c>. The clips' global speed
/// is <see cref="GameSettings.AnimationSpeed"/>.
/// <para>
/// Values the files do not give stay null and are named in <see cref="Problems"/>, unless the executable has a default of
/// its own, which is applied with its address (the remake's rule, renderer.md §1 item 12).
/// </para>
/// </summary>
public sealed class CharacterSettings
{
    /// <summary>
    /// The settler animation slots (types 0..9, pointer table S 008816b8; animation-models.md §3.9). The donkey's set uses
    /// the same names (S 00693880).
    /// </summary>
    public static readonly IReadOnlyList<string> SettlerSlots =
        new[] { "Stand", "Walk", "SwimIdle", "SwimFwd", "WorkLoop0", "WorkLoop1", "WorkLoop2", "Pickup", "PutDown", "Hit" };

    /// <summary>
    /// The animal animation slots (the four names of the animal sets, S 0069b7c0; animation-models.md §3.18).
    /// </summary>
    public static readonly IReadOnlyList<string> AnimalSlots = new[] { "Stand1", "Stand2", "Walk", "Dying" };

    /// <summary>
    /// <c>&lt;Characters scale&gt;</c> (S 008816e0): the model scale of settler meshes, skeleton and animations.
    /// </summary>
    public float? Scale;

    /// <summary>
    /// <c>lod0Range</c>, <c>lod1Range</c>, <c>lod2Range</c> (S 008816f0..f8): the eye distances at which a character switches
    /// to its next mesh (animation-models.md §3.14); null when one is absent.
    /// </summary>
    public float[]? LodRanges;

    /// <summary>
    /// <c>boatOffset</c>, <c>goodOffset</c> (x, z) and <c>goodRotation</c> (degrees) of the carried boat and its cargo
    /// (§3.13); null when absent.
    /// </summary>
    public float[]? BoatOffset, GoodOffset;

    public float? GoodRotation, EvadeRadiusScale, EvadeStart;

    /// <summary>
    /// The settler definitions in file order.
    /// </summary>
    public List<SettlerGfx> Settlers { get; } = new();

    /// <summary>
    /// <c>&lt;Models&gt;&lt;Model file&gt;</c>: the skeletons a definition's <c>model</c> index picks from.
    /// </summary>
    public List<string> Models { get; } = new();

    /// <summary>
    /// The active <c>&lt;Donkey&gt;</c>, or null.
    /// </summary>
    public DonkeyGfx? Donkey;

    /// <summary>
    /// <c>settler_animations.xml</c>.
    /// </summary>
    public AnimationList SettlerAnimations { get; } = new();

    public List<AnimalTypeGfx> Animals { get; } = new();
    public List<ShipGfx> Ships { get; } = new();

    /// <summary>
    /// <c>ships.xml</c>'s status meshes by element name (<c>Freight</c>, <c>Expedition</c>, <c>Soldiers</c>).
    /// </summary>
    public Dictionary<string, string> ShipStatusMeshes { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// The documents that were not there.
    /// </summary>
    public List<string> Missing { get; } = new();

    /// <summary>
    /// Values the renderer needs that the files do not give and the executable has no default for.
    /// </summary>
    public List<string> Problems { get; } = new();

    /// <summary>
    /// The settler definition of a name (<c>&lt;tribe&gt;_&lt;character&gt;</c>, exact), or null. The original falls back to
    /// definition 0 for an unknown name (S 00695490); the caller decides whether to follow it.
    /// </summary>
    public SettlerGfx? Settler(string name) => Settlers.Find(s => s.Name == name);

    /// <summary>
    /// Reads the documents through <paramref name="documents"/>, which gets the logical paths <c>game/character/settler_config.xml</c>,
    /// <c>game/character/settler_animations.xml</c>, <c>game/settings/animals.xml</c> and <c>game/settings/ships.xml</c> (the
    /// game passes the mod set's merged presentation documents) and returns null for a missing one.
    /// </summary>
    public static CharacterSettings Load(Func<string, XDocument?> documents)
    {
        var s = new CharacterSettings();
        XElement? Root(string path)
        {
            if (documents(path)?.Root is { } r) return r;
            s.Missing.Add(path);
            return null;
        }

        if (Root("game/character/settler_config.xml") is { } config) s.ReadConfig(config);
        if (Root("game/character/settler_animations.xml") is { } anims && anims.Element("Animations") is { } list)
            ReadAnimations(list, s.SettlerAnimations, anims.Element("RandomAnimations") ?? list.Element("RandomAnimations"));
        if (Root("game/settings/animals.xml") is { } animals)
            foreach (var e in animals.Elements())
            {
                var set = new AnimationList();
                if (e.Element("Animations") is { } a) ReadAnimations(a, set, null);
                // the type's scale, 1.0 without the attribute (S 0069b7c0)
                s.Animals.Add(new AnimalTypeGfx(e.Name.LocalName, Attr(e, "model"), Attr(e, "mesh"), Float(e, "scale") ?? 1f, set));
            }
        if (Root("game/settings/ships.xml") is { } ships)
            foreach (var e in ships.Elements())
            {
                if (e.Name.LocalName != "Ship")
                {
                    if (Attr(e, "mesh") is { } m) s.ShipStatusMeshes[e.Name.LocalName] = m;
                    continue;
                }
                // ShipDesc +0x04, 1.0 without the attribute (S 00698cb0)
                s.Ships.Add(new ShipGfx(Attr(e, "tribe") ?? "", Float(e, "scale") ?? 1f, Attr(e, "frame"), Attr(e, "mesh"),
                    Attr(e, "model"), Attr(e, "idle"), Attr(e, "move"), Attr(e, "sink")));
            }
        return s;
    }

    void ReadConfig(XElement root)
    {
        var chars = root.Element("Characters") ?? root;
        Scale = Float(chars, "scale");
        if (Scale is null) Problems.Add("settler_config.xml: <Characters scale>");
        var ranges = new[] { Float(chars, "lod0Range"), Float(chars, "lod1Range"), Float(chars, "lod2Range") };
        if (ranges.All(r => r is not null)) LodRanges = ranges.Select(r => r!.Value).ToArray();
        else Problems.Add("settler_config.xml: <Characters lod0Range lod1Range lod2Range> (characters keep their first mesh)");
        BoatOffset = Floats(chars, "boatOffset", 2);
        GoodOffset = Floats(chars, "goodOffset", 2);
        GoodRotation = Float(chars, "goodRotation");
        EvadeRadiusScale = Float(chars, "evadeRadiusScale");
        EvadeStart = Float(chars, "evadeStart");
        foreach (var e in chars.Elements("Character"))
        {
            // a definition without name or color is skipped (S 00694c00)
            if (Attr(e, "name") is not { } name || Attr(e, "color") is not { } color) continue;
            // slotMap "default", model 0 and link "SLOT_HandR" are CharacterModelDef's defaults (S 00694c00)
            Settlers.Add(new SettlerGfx(name, MeshList(e).ToArray(), color, Attr(e, "slotMap") ?? "default",
                int.TryParse(Attr(e, "model"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int model) ? model : 0,
                Attr(e, "link") ?? "SLOT_HandR"));
        }
        foreach (var m in root.Descendants("Models").Elements("Model"))
            if (Attr(m, "file") is { } f) Models.Add(f);
        if (root.Element("Donkey") is { } d)
        {
            var set = new AnimationList();
            if (d.Element("Animations") is { } a) ReadAnimations(a, set, null);
            // scale 1.0 without the attribute (S 00693880); an empty link means no bone (S 00694a70)
            Donkey = new DonkeyGfx(Float(d, "scale") ?? 1f, MeshList(d).ToArray(), Attr(d, "model"), Attr(d, "link") ?? "", set);
        }
    }

    // mesh, mesh1, mesh2, mesh3: the list stops at the first missing one (animation-models.md §6.1)
    static IEnumerable<string> MeshList(XElement e)
    {
        foreach (var a in new[] { "mesh", "mesh1", "mesh2", "mesh3" })
        {
            if (Attr(e, a) is not { } m) yield break;
            yield return m;
        }
    }

    static void ReadAnimations(XElement list, AnimationList set, XElement? random)
    {
        // children with another element name are skipped (S 006caea0)
        foreach (var a in list.Elements("Animation"))
        {
            if (Attr(a, "name") is not { } name || Attr(a, "filename") is not { } file) continue;
            int tribes = int.TryParse(Attr(a, "tribes"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int t) ? t : 0;
            set.Add(new CharacterAnimation(name, file, tribes, Events(a)));
        }
        if (random is null) return;
        // every child is one group, whatever its element name (LoadRandomAnimationsXml S 006cb130)
        foreach (var g in random.Elements())
            set.RandomGroups.Add(new RandomAnimationGroup(Attr(g, "item"), Float(g, "minDelay") ?? 0, Float(g, "maxDelay") ?? 0,
                g.Elements("Animation").Where(x => Attr(x, "src") is not null)
                    .Select(x => (Attr(x, "src")!, Float(x, "probability") ?? 1f)).ToArray()));
    }

    // every child is an event of its element's kind; which kinds make events is the presentation's (its clip event kinds)
    static AnimationEvent[] Events(XElement a) =>
        a.Elements()
            .Select(e => new AnimationEvent(e.Name.LocalName, Float(e, "start") ?? 0, Float(e, "duration") ?? 0, Attr(e, "name") ?? "",
                Attr(e, "slot"), Floats(e, "offset", 3)) { Attributes = AnimationEvent.AttributesOf(e) })
            .ToArray();

    static string? Attr(XElement e, string name)
    {
        var v = e.Attribute(name)?.Value.Trim();
        return string.IsNullOrEmpty(v) ? null : v;
    }

    static float? Float(XElement e, string name) =>
        Attr(e, name) is { } v && float.TryParse(v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)[0], NumberStyles.Float,
            CultureInfo.InvariantCulture, out float f) ? f : null;

    static float[]? Floats(XElement e, string name, int n)
    {
        if (Attr(e, name) is not { } v) return null;
        var parts = v.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < n) return null;
        var r = new float[n];
        for (int i = 0; i < n; i++)
            if (!float.TryParse(parts[i], NumberStyles.Float, CultureInfo.InvariantCulture, out r[i])) return null;
        return r;
    }
}
