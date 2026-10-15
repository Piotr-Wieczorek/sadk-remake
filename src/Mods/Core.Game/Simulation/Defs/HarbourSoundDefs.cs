using Sadk.Engine.Registry;

namespace Core.Game.Defs;

/// `HarbourProperty` (0x9c, ctor S 00554900; properties-data.md §2.9), `hp_*`: one record per facing; the id is the
/// orientation stored in maps.
public class HarbourDef : Def
{
    string name = "unknown", gfxName = "unknown";

    /// `hp_setName` (`"south west"`). The default is not given in the documents; `"unknown"` as in the siblings.
    public string Name { get => name; set => Set(ref name, value); }

    /// `hp_setWaterStreetPosition(h, index, x, y)`: four cell offsets, default (0, 0).
    public DefList<Position> WaterStreetPositions { get; } = new(Enumerable.Repeat(new Position(0, 0), 4));

    /// `hp_setShipPosition(h, row, col, x, y)` → `[row * 2 + col]`: eight cell offsets, default (0, 0).
    public DefList<Position> ShipPositions { get; } = new(Enumerable.Repeat(new Position(0, 0), 8));

    /// `hp_setGfxName` (`"dummy"`); default as `Name`.
    [Presentation]
    public string GfxName { get => gfxName; set => Set(ref gfxName, value); }
}

/// `SoundProperty` (0x5c, inline, ctor S 00555a80; properties-data.md §2.9), `sn_*`. Presentation only: not part of
/// the simulation, so not part of the checksum.
[Presentation]
public class SoundDef : Def
{
    string name = "unknown";
    bool looping, is3D = true, percussion;
    SoundType type = SoundType.Sound;
    int volume = 255, priority;
    float minDistance3D = 1.0f, maxDistance3D = 1e9f, distance2D = 10.0f, minDistance3DScaledSquared = 1.0f;
    Ref<TribeDef>? musicTribe;

    /// `sn_setName` (`FindSoundIdByName` S 00545f70).
    public string Name { get => name; set => Set(ref name, value); }

    /// `sn_addFileName`: variants; plain append.
    public DefList<string> FileNames { get; } = new();

    /// `sn_setLooping` (the byte the Ghidra struct calls `playAtHighSpeed`, S 00550bc0).
    public bool Looping { get => looping; set => Set(ref looping, value); }

    /// `sn_setType`; default `Sound`. The setter S 00555a10 also clears `Is3D` for music and GUI.
    public SoundType Type { get => type; set => Set(ref type, value); }

    /// `sn_setVolume`; default 255.
    public int Volume { get => volume; set => Set(ref volume, value); }

    /// `sn_setPriority`.
    public int Priority { get => priority; set => Set(ref priority, value); }

    /// `sn_set3DMinDistance`; default 1.0.
    public float MinDistance3D { get => minDistance3D; set => Set(ref minDistance3D, value); }

    /// `+0x58`: `(v * 30)²`, stored by `sn_set3DMinDistance` (S 00555a40); the ctor sets 1.0, not what the setter
    /// would give for 1.0.
    public float MinDistance3DScaledSquared { get => minDistance3DScaledSquared; set => Set(ref minDistance3DScaledSquared, value); }

    /// `sn_set3DMaxDistance`; default 1e9; never set in the data.
    public float MaxDistance3D { get => maxDistance3D; set => Set(ref maxDistance3D, value); }

    /// `sn_set3DSound`; default true.
    public bool Is3D { get => is3D; set => Set(ref is3D, value); }

    /// `sn_set2DDistance`; default 10.
    public float Distance2D { get => distance2D; set => Set(ref distance2D, value); }

    /// `sn_setMusicTribe`.
    public Ref<TribeDef>? MusicTribe { get => musicTribe; set => Set(ref musicTribe, value); }

    /// `sn_setPercussion`.
    public bool Percussion { get => percussion; set => Set(ref percussion, value); }
}
