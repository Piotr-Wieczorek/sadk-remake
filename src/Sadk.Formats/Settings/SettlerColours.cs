using System.Globalization;
using System.Xml.Linq;
using Sadk.Formats.Container;
using Sadk.Formats.Images;

namespace Sadk.Formats.Settings;

/// <summary>
/// One <c>&lt;Character&gt;</c> of <c>character\settler_config.xml</c> (CCharacterMgr::LoadFromXml S 00695130): the meshes of its
/// levels of detail, the colour-index texture and the colour map that fills its palette.
/// </summary>
public sealed class SettlerDef
{
    public string Name = "", Mesh = "", Color = "", SlotMap = "";
    public string? Mesh1, Mesh2, Mesh3;
    public IEnumerable<string> Meshes => new[] { Mesh, Mesh1, Mesh2, Mesh3 }.Where(m => m is not null)!;
}

/// <summary>
/// The settlers' colours (sadk-resurrected docs/sim/animation-models.md §3.15): the character definitions, the
/// colour ramps of <c>character\color_slots.xml</c> grouped by slot name (ColorMapTable::LoadFromXml S 006c9d20,
/// AddRampVariant S 006c9bc0) and the colour maps that assign a ramp group to each of the 16 palette slots.
/// A ramp variant is 16 ARGB colours, index 0 the lit end.
/// </summary>
public sealed class SettlerColours
{
    public List<SettlerDef> Characters { get; } = new();
    public List<(string Name, List<uint[]> Variants)> RampGroups { get; } = new();
    public List<(string Name, int[] RampIndexBySlot)> ColourMaps { get; } = new();
    public List<string> Log { get; } = new();
    readonly Dictionary<string, int> groupIndex = new(StringComparer.Ordinal);

    public static SettlerColours Load(GameSettings settings) =>
        Load(GameSettings.Xml(settings.Resolve("[data]\\character\\settler_config.xml")),
            GameSettings.Xml(settings.Resolve("[data]\\character\\color_slots.xml")), (path, log) => LoadTable(path, settings, log));

    /// <summary>
    /// The colours from the two documents as given (the game's merged presentation documents) and a reader of the ramp
    /// tables a <c>texture</c> attribute names (the reference as written, a list for its problems); the reader returns null
    /// for a table that is missing or does not load, which then adds no variant (S 006c9d20).
    /// </summary>
    public static SettlerColours Load(XDocument config, XDocument slots, Func<string, List<string>, TgaImage?> table)
    {
        var c = new SettlerColours();
        foreach (var e in config.Descendants("Character"))
        {
            string? A(string n) => e.Attribute(n)?.Value;
            if (A("name") is not { } name || A("color") is not { } color) continue;      // both required
            c.Characters.Add(new SettlerDef
            {
                Name = name, Mesh = A("mesh") ?? "", Mesh1 = A("mesh1"), Mesh2 = A("mesh2"), Mesh3 = A("mesh3"),
                Color = color, SlotMap = A("slotMap") ?? "",
            });
        }
        foreach (var r in slots.Descendants("ColorRamps").Elements("ColorRamp"))
            if (r.Attribute("slot")?.Value is { } slot)
                foreach (var v in c.Variants(r, table)) c.AddVariant(slot, v);
        foreach (var m in slots.Descendants("ColorMaps").Elements())      // the element name is not tested
        {
            var bySlot = Enumerable.Repeat(-1, 16).ToArray();
            foreach (var mat in m.Elements("Material"))
            {
                if (!int.TryParse(mat.Attribute("index")?.Value, out int index) || index < 1 || index > 16) continue;
                bySlot[index - 1] = mat.Attribute("slot")?.Value is { } s && c.groupIndex.TryGetValue(s, out int g) ? g : -1;
            }
            c.ColourMaps.Add((m.Attribute("name")?.Value ?? "", bySlot));
        }
        return c;
    }

    /// <summary>
    /// <c>g_PlayerColors</c> S 0087ead8 before <c>scripts\menu.cfg</c> runs: the program image's eight entries, red, green, blue
    /// (players-victory.md §2: blue, red, green, yellow, white, black, magenta, grey; the component order answered live
    /// 2026-10-12). Executable data, not game data: an entry <c>menu.cfg</c> does not set keeps its value.
    /// </summary>
    static readonly float[][] ImagePlayerColours =
    {
        new[] { 0f, 0f, 1f }, new[] { 1f, 0f, 0f }, new[] { 0f, 1f, 0f }, new[] { 1f, 1f, 0f },
        new[] { 1f, 1f, 1f }, new[] { 0f, 0f, 0f }, new[] { 1f, 0f, 1f }, new[] { 0.5f, 0.5f, 0.5f },
    };

    /// <summary>
    /// <c>g_PlayerColors</c> S 0087ead8 as <c>scripts\menu.cfg</c> sets them (<c>menu.setPlayerColor(i, r, g, b)</c> S 005d9e00,
    /// players-victory.md): eight RGB colours; an entry the file does not set keeps the program image's value. A missing or
    /// unreadable <c>menu.cfg</c> is reported in <c>log</c>.
    /// </summary>
    public static float[][] PlayerColours(GameSettings settings, List<string>? log = null)
    {
        string text;
        try { text = System.Text.Encoding.Latin1.GetString(SadkContainer.ReadFile(settings.Resolve("[data]\\scripts\\menu.cfg"))); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            log?.Add($"menu.cfg: {e.Message}; the player colours keep the program image's values");
            return ImagePlayerColours.Select(c => (float[])c.Clone()).ToArray();
        }
        return PlayerColours(text);
    }

    /// <summary>
    /// <c>g_PlayerColors</c> as the text of a <c>menu.cfg</c> sets them (the game reads the converted file through its file
    /// system): eight RGB colours, an entry the text does not set keeping the program image's value; null text (no file)
    /// keeps all of them.
    /// </summary>
    public static float[][] PlayerColours(string? text)
    {
        var colours = ImagePlayerColours.Select(c => (float[])c.Clone()).ToArray();
        if (text is null) return colours;
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text,
                     @"setPlayerColor\s*\(\s*(\d+)\s*,\s*([-\d.]+)\s*,\s*([-\d.]+)\s*,\s*([-\d.]+)\s*\)"))
        {
            int i = int.Parse(m.Groups[1].Value);
            if (i is < 0 or > 7) continue;
            colours[i] = new[] { F(m.Groups[2].Value), F(m.Groups[3].Value), F(m.Groups[4].Value) };
        }
        return colours;
        static float F(string v) => float.Parse(v, CultureInfo.InvariantCulture);
    }

    void AddVariant(string slot, uint[] v)
    {
        if (!groupIndex.TryGetValue(slot, out int g)) { g = RampGroups.Count; groupIndex[slot] = g; RampGroups.Add((slot, new())); }
        RampGroups[g].Variants.Add(v);
    }

    /// <summary>
    /// The variants one <c>&lt;ColorRamp&gt;</c> adds, by the first attribute present: <c>solid</c>, <c>lit</c>/<c>dark</c>, <c>texture</c> (one per
    /// row), else the 16 <c>value</c> children.
    /// </summary>
    IEnumerable<uint[]> Variants(XElement r, Func<string, List<string>, TgaImage?> table)
    {
        if (r.Attribute("solid") is { } solid)
        {
            var col = Pack(Floats(solid.Value));
            yield return Enumerable.Repeat(col, 16).ToArray();
        }
        else if (r.Attribute("lit") is { } lit && r.Attribute("dark") is { } dark)
        {
            float[] l = Floats(lit.Value), d = Floats(dark.Value);       // ColorRamp16::FillGradient S 006c11d0
            var v = new uint[16];
            for (int i = 0; i < 16; i++)
            {
                float t = i * 0.06666667f;
                v[i] = Pack(new[] { l[0] + t * (d[0] - l[0]), l[1] + t * (d[1] - l[1]), l[2] + t * (d[2] - l[2]) });
            }
            yield return v;
        }
        else if (r.Attribute("texture") is { } tex)
        {
            var img = table(tex.Value, Log);
            if (img is null) yield break;
            int rows = int.TryParse(r.Attribute("rows")?.Value, out int n) && n > 0 ? n : img.Height;
            for (int y = 0; y < Math.Min(rows, img.Height); y++)
            {
                var v = new uint[16];
                for (int i = 0; i < 16; i++) v[i] = img[Math.Min(i, img.Width - 1), y] | 0xff000000u;
                yield return v;
            }
        }
        else
        {
            // the first 16 children's value="r g b" (animation-models.md §3.15 part 2); what the original makes of fewer
            // children or of a child without a value is not known, so such a ramp adds no variant and is reported
            var children = r.Elements().Take(16).ToList();
            if (children.Count == 16 && children.All(e => e.Attribute("value") is not null))
                yield return children.Select(e => Pack(Floats(e.Attribute("value")!.Value))).ToArray();
            else Log.Add($"ColorRamp slot=\"{r.Attribute("slot")?.Value}\": no solid, lit and dark, texture or 16 values; no variant");
        }
    }

    static TgaImage? LoadTable(string path, GameSettings settings, List<string> log)
    {
        // three ramps name "data\character\..." without the [data] prefix; Resolve reads them below [data] (OriginalReference)
        var full = settings.Resolve(path);
        try { return TgaImage.Parse(SadkContainer.ReadFile(full)); }
        catch (Exception e) { log.Add($"ramp table {path}: {e.Message}"); return null; }
    }

    /// <summary>
    /// Gfx_PackColorARGB S 004a8380: each component clamped to 0..1, times 255, rounded half to even; alpha 255.
    /// </summary>
    static uint Pack(float[] c)
    {
        uint B(float x) => (uint)MathF.Round(Math.Clamp(x, 0, 1) * 255f);
        return 0xff000000u | B(c[0]) << 16 | B(c.Length > 1 ? c[1] : 0) << 8 | B(c.Length > 2 ? c[2] : 0);
    }

    static float[] Floats(string s) =>
        s.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Select(x => float.Parse(x, CultureInfo.InvariantCulture)).ToArray();
}

/// <summary>
/// The settlers' random palettes (ColorMapTable::BuildRandomPalette S 006c9770): one generator per process, the
/// function-local static of CCharacterMgr::CreateCharacter seeded 0x5432ace0 and never reseeded, advanced by every
/// settler created; one draw per slot in slot order, the chosen variant copied reversed into the slot's row.
/// </summary>
public sealed class PaletteGenerator
{
    readonly ParkMiller rng = new(0x5432ace0);

    /// <summary>
    /// The variant chosen for each slot by the last Build (for checks).
    /// </summary>
    public int[] LastVariants { get; } = new int[16];

    /// <summary>
    /// 256 ARGB colours, row = slot, column = shade (column 0 the darkest).
    /// </summary>
    public uint[] Build(SettlerColours c, string slotMap)
    {
        var palette = new uint[256];
        Build(c, slotMap, palette);
        return palette;
    }

    /// <summary>
    /// <see cref="Build(SettlerColours, string)"/> into <paramref name="palette"/> (256 colours), for a caller that copies the
    /// colours on and keeps one array for every settler.
    /// </summary>
    public void Build(SettlerColours c, string slotMap, uint[] palette)
    {
        (string Name, int[] RampIndexBySlot) map = default;
        foreach (var m in c.ColourMaps)
            if (m.Name == slotMap) { map = m; break; }
        if (map.RampIndexBySlot is null) map = c.ColourMaps.Count > 0 ? c.ColourMaps[0] : ("", Enumerable.Repeat(-1, 16).ToArray());
        for (int slot = 0; slot < 16; slot++)
        {
            int g = map.RampIndexBySlot[slot];
            if (g < 0 || g >= c.RampGroups.Count || c.RampGroups[g].Variants.Count == 0)
            {
                // the engine reads before its array here; no shipped map has such a slot. Magenta marks it.
                for (int i = 0; i < 16; i++) palette[slot * 16 + i] = 0xffff00ffu;
                LastVariants[slot] = -1;
                continue;
            }
            var variants = c.RampGroups[g].Variants;
            int v = (int)(rng.Next() % (uint)variants.Count);      // NextInRange(0, count - 1), also for one variant
            LastVariants[slot] = v;
            for (int i = 0; i < 16; i++) palette[slot * 16 + i] = variants[v][15 - i];
        }
    }
}
