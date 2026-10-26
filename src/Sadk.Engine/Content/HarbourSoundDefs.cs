using Sadk.Engine.Registry;

namespace Sadk.Engine.Content;

/// <summary>
/// <c>HarbourProperty</c> (0x9c, ctor S 00554900; properties-data.md §2.9), <c>hp_*</c>: one record per facing; the id is the
/// orientation stored in maps.
/// </summary>
[ModApi]
public class HarbourDef : Def
{
    string name = "unknown", gfxName = "unknown";

    /// <summary>
    /// <c>hp_setName</c> (<c>"south west"</c>). The default is not given in the documents; <c>"unknown"</c> as in the siblings.
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>hp_setWaterStreetPosition(h, index, x, y)</c>: four cell offsets, default (0, 0).
    /// </summary>
    public DefList<Position> WaterStreetPositions { get; } = new(Enumerable.Repeat(new Position(0, 0), 4));

    /// <summary>
    /// <c>hp_setShipPosition(h, row, col, x, y)</c> → <c>[row * 2 + col]</c>: eight cell offsets, default (0, 0).
    /// </summary>
    public DefList<Position> ShipPositions { get; } = new(Enumerable.Repeat(new Position(0, 0), 8));

    /// <summary>
    /// <c>hp_setGfxName</c> (<c>"dummy"</c>); default as <c>Name</c>.
    /// </summary>
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }
}

/// <summary>
/// <c>SoundProperty</c> (0x5c, inline, ctor S 00555a80; properties-data.md §2.9), <c>sn_*</c>. Presentation only: not part of
/// the simulation, so not part of the checksum.
/// </summary>
[ModApi]
[Presentation]
public class SoundDef : Def
{
    string name = "unknown";
    bool looping, is3D = true, percussion;
    SoundType type = SoundType.Sound;
    int volume = 255, priority;
    float minDistance3D = 1.0f, maxDistance3D = 1e9f, distance2D = 10.0f, minDistance3DScaledSquared = 1.0f;
    Ref<TribeDef>? musicTribe;

    /// <summary>
    /// <c>sn_setName</c> (<c>FindSoundIdByName</c> S 00545f70).
    /// </summary>
    public string Name { get => name; set => Set(ref name, value); }

    /// <summary>
    /// <c>sn_addFileName</c>: variants; plain append.
    /// </summary>
    public DefList<string> FileNames { get; } = new();

    /// <summary>
    /// <c>sn_setLooping</c> (the byte the Ghidra struct calls <c>playAtHighSpeed</c>, S 00550bc0).
    /// </summary>
    public bool Looping { get => looping; set => Set(ref looping, value); }

    /// <summary>
    /// <c>sn_setType</c>; default <c>Sound</c>. The setter S 00555a10 also clears <c>Is3D</c> for music and GUI.
    /// </summary>
    public SoundType Type { get => type; set => Set(ref type, value); }

    /// <summary>
    /// <c>sn_setVolume</c>; default 255.
    /// </summary>
    public int Volume { get => volume; set => Set(ref volume, value); }

    /// <summary>
    /// <c>sn_setPriority</c>.
    /// </summary>
    public int Priority { get => priority; set => Set(ref priority, value); }

    /// <summary>
    /// <c>sn_set3DMinDistance</c>; default 1.0.
    /// </summary>
    public float MinDistance3D { get => minDistance3D; set => Set(ref minDistance3D, value); }

    /// <summary>
    /// <c>+0x58</c>: <c>(v * 30)²</c>, stored by <c>sn_set3DMinDistance</c> (S 00555a40); the ctor sets 1.0, not what the setter
    /// would give for 1.0.
    /// </summary>
    public float MinDistance3DScaledSquared { get => minDistance3DScaledSquared; set => Set(ref minDistance3DScaledSquared, value); }

    /// <summary>
    /// <c>sn_set3DMaxDistance</c>; default 1e9; never set in the data.
    /// </summary>
    public float MaxDistance3D { get => maxDistance3D; set => Set(ref maxDistance3D, value); }

    /// <summary>
    /// <c>sn_set3DSound</c>; default true.
    /// </summary>
    public bool Is3D { get => is3D; set => Set(ref is3D, value); }

    /// <summary>
    /// <c>sn_set2DDistance</c>; default 10.
    /// </summary>
    public float Distance2D { get => distance2D; set => Set(ref distance2D, value); }

    /// <summary>
    /// <c>sn_setMusicTribe</c>.
    /// </summary>
    public Ref<TribeDef>? MusicTribe { get => musicTribe; set => Set(ref musicTribe, value); }

    /// <summary>
    /// <c>sn_setPercussion</c>.
    /// </summary>
    public bool Percussion { get => percussion; set => Set(ref percussion, value); }
}
