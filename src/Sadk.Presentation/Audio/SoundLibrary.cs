using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;

namespace Sadk.Presentation.Audio;

/// <summary>
/// One sound definition as the audio reads it: a <see cref="SoundDef"/> of the registry (<c>SoundProperty</c>, 0x5c, ctor
/// S 00555a80; audio.md §2.1), which the original's <c>sounds.lua</c> and any mod's data stage write with the <c>sn_*</c>
/// setters. A mod adds or replaces sounds there, never here.
/// </summary>
[ModApi(Since = "0.4")]
public sealed record SoundRecord
{
    /// <summary>
    /// The sound property id (<c>+0x00</c>, the key everything plays by).
    /// </summary>
    public int Id { get; init; }

    /// <summary>
    /// The registry key (<c>sound_uiClick0</c>), for messages.
    /// </summary>
    public string Key { get; init; } = "";

    /// <summary>
    /// <c>+0x04</c> <c>sn_setName</c>: the name XML and the interface play it by.
    /// </summary>
    public string Name { get; init; } = "";

    /// <summary>
    /// <c>+0x20</c>: the files; several are random variants.
    /// </summary>
    public IReadOnlyList<string> Files { get; init; } = Array.Empty<string>();

    /// <summary>
    /// <c>+0x30</c> <c>sn_setLooping</c>.
    /// </summary>
    public bool Looping { get; init; }

    /// <summary>
    /// <c>+0x34</c> <c>sn_setType</c>: the category (0 Ambient, 1 Music, 2 GUI, 3 Sound).
    /// </summary>
    public SoundType Type { get; init; } = SoundType.Sound;

    /// <summary>
    /// <c>+0x38</c> <c>sn_setVolume</c>, 0..255.
    /// </summary>
    public int Volume { get; init; } = 255;

    /// <summary>
    /// <c>+0x3c</c> <c>sn_setPriority</c>: the UI player's pre-emption rule (<see cref="UiSoundPlayer"/>).
    /// </summary>
    public int Priority { get; init; }

    /// <summary>
    /// <c>+0x40</c> <c>sn_set3DMinDistance</c>.
    /// </summary>
    public float MinDistance3D { get; init; } = 1f;

    /// <summary>
    /// <c>+0x44</c> <c>sn_set3DMaxDistance</c>.
    /// </summary>
    public float MaxDistance3D { get; init; } = 1e9f;

    /// <summary>
    /// <c>+0x48</c> <c>sn_set3DSound</c>: positional (<c>FSOUND_HW3D</c>) or plain (<c>FSOUND_2D</c>).
    /// </summary>
    public bool Is3D { get; init; } = true;

    /// <summary>
    /// <c>+0x4c</c> <c>sn_set2DDistance</c>: the emitter radius.
    /// </summary>
    public float Distance2D { get; init; } = 10f;

    /// <summary>
    /// <c>+0x50</c> <c>sn_setMusicTribe</c>: the tribe's original id, −1 for none (the playlist's group key).
    /// </summary>
    public int MusicTribe { get; init; } = -1;

    /// <summary>
    /// <c>+0x54</c> <c>sn_setPercussion</c>.
    /// </summary>
    public bool Percussion { get; init; }

    /// <summary>
    /// <c>+0x58</c>: the squared audibility distance of <c>Play3D</c> (<c>(30 × minDistance3D)²</c>, 1.0 when never set).
    /// </summary>
    public float AudibleDistanceSq { get; init; } = 1f;

    /// <summary>
    /// The record of a definition with its id.
    /// </summary>
    public static SoundRecord From(SoundDef d, int id, string key = "") => new()
    {
        Id = id, Key = key, Name = d.Name, Files = d.FileNames.ToArray(), Looping = d.Looping, Type = d.Type, Volume = d.Volume,
        Priority = d.Priority, MinDistance3D = d.MinDistance3D, MaxDistance3D = d.MaxDistance3D, Is3D = d.Is3D,
        Distance2D = d.Distance2D, MusicTribe = d.MusicTribe?.Entry?.Id ?? -1, Percussion = d.Percussion,
        AudibleDistanceSq = d.MinDistance3DScaledSquared,
    };
}

/// <summary>
/// A loaded sound file, <c>SoundEntry</c> of the original's <c>SoundManager</c> (0x34, S 005c7250): its index is the "sound id"
/// every player plays. One entry per distinct file reference, stream flag and 3D flag (<c>FindEntry</c> S 005c6d00); the loop
/// mode is the first record's (it is not part of the key).
/// </summary>
/// <param name="Reference">the file as the record names it (<c>[data]\sound\uiClick0.wav</c>)</param>
/// <param name="Path">the logical path it resolves to; null when no file has that name (the original appends id −1)</param>
/// <param name="Stream">a music record's file: streamed (<c>type == 1</c>)</param>
/// <param name="Positional">loaded as 3D (<c>is3D</c>)</param>
/// <param name="Looping">the loop mode is not "off" (<c>loopMode</c> 0 or 1)</param>
[ModApi(Since = "0.4")]
public sealed record SoundEntry(string Reference, string? Path, bool Stream, bool Positional, bool Looping)
{
    /// <summary>
    /// <c>FSOUND_Sample_SetMinMaxDistance</c>: set for every 3D record that uses the entry, so the last one's.
    /// </summary>
    public float MinDistance { get; internal set; } = 1f;

    /// <summary>
    /// The maximum distance set with <see cref="MinDistance"/>.
    /// </summary>
    public float MaxDistance { get; internal set; } = 1e9f;
}

/// <summary>
/// The sound table: the records in the original's order (ascending signed id, as <c>std::map&lt;int, SoundProperty&gt;</c>
/// iterates) and the loaded files with the variants of each record, as <c>Sound_LoadSoundsFromProperties</c> S 0056b190 makes
/// them (audio.md §3.1). Built from the registry's <c>sound</c> kind, so whatever a mod adds or replaces there plays.
/// </summary>
[ModApi(Since = "0.4")]
public sealed class SoundLibrary
{
    readonly List<SoundRecord> records = new();
    readonly Dictionary<int, SoundRecord> byId = new();
    readonly Dictionary<int, int[]> variants = new();
    readonly List<SoundEntry> entries = new();
    readonly Dictionary<string, int> names = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> keys = new(StringComparer.Ordinal);
    readonly Dictionary<int, SoundRecord> recordOfEntry = new();
    readonly List<string> problems = new();

    /// <summary>
    /// An empty table (no sounds: nothing plays).
    /// </summary>
    public SoundLibrary() { }

    /// <param name="recordsInIdOrder">the records, ascending signed id</param>
    /// <param name="resolve">a record's file reference to a logical path, null when no file has that name (the original's
    /// <c>FileScan::ResolvePath</c> S 006ef8a0: by name over <c>data\game</c> and <c>data\lobby</c>)</param>
    public SoundLibrary(IEnumerable<SoundRecord> recordsInIdOrder, Func<string, string?> resolve)
    {
        var entryIndex = new Dictionary<(string, bool, bool), int>();
        foreach (var r in recordsInIdOrder)
        {
            records.Add(r);
            byId[r.Id] = r;
            names.TryAdd(r.Name, r.Id);
            if (r.Key.Length > 0) keys.TryAdd(r.Key, r.Id);
            // S 0056b190: type == 1 is streamed; loopMode = looping ? (music ? bidi : normal) : off; mode3d = is3D
            bool stream = r.Type == SoundType.Music;
            var group = new int[r.Files.Count];
            for (int i = 0; i < r.Files.Count; i++)
            {
                var reference = r.Files[i];
                if (!entryIndex.TryGetValue((reference, stream, r.Is3D), out int index))
                {
                    var path = resolve(reference);
                    if (path is null)
                    {
                        // [known] SoundManager::LoadSound S 005c7250 returns −1 when FMOD cannot open the file, and S 0056b190
                        // appends it (passing −1 on to SetEntryMinMaxDistance / SetEntryPriority too); a later play is an
                        // out-of-range access. Here nothing plays. This covers names that do not resolve; a file that resolves
                        // but does not decode also gives −1 in the original, here it fails when it first plays.
                        problems.Add($"{r.Key} ({r.Id:x8}): {reference} not found");
                        group[i] = -1;
                        continue;
                    }
                    index = entries.Count;
                    entries.Add(new SoundEntry(reference, path, stream, r.Is3D, r.Looping));
                    entryIndex[(reference, stream, r.Is3D)] = index;
                }
                group[i] = index;
                recordOfEntry.TryAdd(index, r);
                if (r.Is3D) { entries[index].MinDistance = r.MinDistance3D; entries[index].MaxDistance = r.MaxDistance3D; }
            }
            variants[r.Id] = group;
        }
    }

    /// <summary>
    /// The table of a registry's <c>sound</c> kind, then the presentation's own sounds (<see cref="ReadDocument"/>, the remake's:
    /// played as the registry's are, but no registry entry); one whose key the registry has, or whose id its key hashes to is
    /// taken, is left out (a problem).
    /// </summary>
    public static SoundLibrary FromRegistry(Registry registry, Func<string, string?> resolve, IEnumerable<SoundRecord>? presentation = null)
    {
        var list = new List<SoundRecord>();
        foreach (var e in registry.EntriesById(BaseKinds.Sound))
            if (e.Definition is SoundDef d) list.Add(SoundRecord.From(d, e.Id, e.Key));
        var skipped = new List<string>();
        var ids = list.Select(r => r.Id).ToHashSet();
        var keys = list.Select(r => r.Key).ToHashSet(StringComparer.Ordinal);
        foreach (var r in presentation ?? [])
        {
            if (keys.Contains(r.Key)) continue;
            if (!ids.Add(r.Id)) { skipped.Add($"{r.Key} ({r.Id:x8}): its id is another sound's"); continue; }
            keys.Add(r.Key);
            list.Add(r);
        }
        var library = new SoundLibrary(list, resolve);
        library.problems.AddRange(skipped);
        return library;
    }

    /// <summary>
    /// The sounds of a presentation sound document (<c>AudioService.SoundsDocument</c>): <c>&lt;Sound key name type looping is3D
    /// distance2D volume priority&gt;</c> with its <c>&lt;File&gt;</c> elements; the id is the one its key hashes to
    /// (<see cref="Registry.IdFromKey"/>), as a registry entry without an original id gets. A sound without a key is left out.
    /// </summary>
    public static IReadOnlyList<SoundRecord> ReadDocument(System.Xml.Linq.XDocument? document)
    {
        var list = new List<SoundRecord>();
        foreach (var s in document?.Root?.Elements("Sound") ?? [])
        {
            if ((string?)s.Attribute("key") is not { Length: > 0 } key) continue;
            static float F(System.Xml.Linq.XElement e, string n, float d) =>
                float.TryParse((string?)e.Attribute(n), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : d;
            list.Add(new SoundRecord
            {
                Id = Registry.IdFromKey(key), Key = key, Name = (string?)s.Attribute("name") ?? key,
                Files = s.Elements("File").Select(f => f.Value.Trim()).Where(f => f.Length > 0).ToArray(),
                Looping = (bool?)s.Attribute("looping") ?? false,
                Type = Enum.TryParse<SoundType>((string?)s.Attribute("type"), true, out var t) ? t : SoundType.Sound,
                Volume = (int)F(s, "volume", 255), Priority = (int)F(s, "priority", 0),
                Is3D = (bool?)s.Attribute("is3D") ?? true, Distance2D = F(s, "distance2D", 10f),
            });
        }
        return list;
    }

    /// <summary>
    /// The records in the original's order.
    /// </summary>
    public IReadOnlyList<SoundRecord> Records => records;

    /// <summary>
    /// The loaded files; a sound id is an index here.
    /// </summary>
    public IReadOnlyList<SoundEntry> Entries => entries;

    /// <summary>
    /// Files that were not found, each with its record.
    /// </summary>
    public IReadOnlyList<string> Problems => problems;

    /// <summary>
    /// A record by its id.
    /// </summary>
    public SoundRecord? Get(int id) => byId.GetValueOrDefault(id);

    /// <summary>
    /// The id of the first record (in id order) with this name, −1 when none (<c>PropertiesDb::FindSoundIdByName</c> S 00545f70,
    /// <c>UiResourceManager::RegisterSound</c> S 00494080).
    /// </summary>
    public int FindIdByName(string name) => names.TryGetValue(name, out int id) ? id : -1;

    /// <summary>
    /// The id of the record with this registry key (<c>music_main</c>, the Lua global <c>sounds.lua</c> creates it under), −1
    /// when none.
    /// </summary>
    public int FindIdByKey(string key) => keys.TryGetValue(key, out int id) ? id : -1;

    /// <summary>
    /// The sound ids of a record's variants (empty for an unknown id; −1 where a file was not found).
    /// </summary>
    public IReadOnlyList<int> Variants(int id) => variants.TryGetValue(id, out var g) ? g : Array.Empty<int>();

    /// <summary>
    /// <c>SoundSystem::FindPropertyBySoundId</c> S 0056a190: the first record (in id order) one of whose variants is this sound
    /// id, or null.
    /// </summary>
    public SoundRecord? RecordOfEntry(int entry) => recordOfEntry.GetValueOrDefault(entry);
}
