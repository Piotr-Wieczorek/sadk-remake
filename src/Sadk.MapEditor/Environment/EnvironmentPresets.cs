using System.Xml.Linq;
using Core.MapEditor.Dialogs;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The environment dialog's presets from the original's own form (docs/remake/map-editor.md §3.3): a map's <c>.bin</c> sidecar
/// (<see cref="EnvData.ParseBin"/>, <c>MapEnvData::LoadBin</c> S 006aea80) in <c>mapeditor/presets/environment/</c> is a preset
/// of the map's own values, named by its file. core.mapeditor ships DnG-AdK-Mapedit's 25 environment presets so (its
/// <c>Environment presets/*.bin</c>, public domain): data files, read as the original reads a map's environment. [known]
/// DnG-AdK-Mapedit labels the second and third colour of each component light and ambient; the original's reader
/// (<c>EnvData::Load</c> S 006ae220) takes them as ambient and light, and the presets' values (the second the darker) fit the
/// original's reading, so they are read as the original reads them. A map maker drops further <c>.bin</c> files (any map's) into
/// the user's folder of the kind.
/// <para>
/// A preset goes into the map's own values, a chosen hour's or a chosen zone's (<see cref="Take"/>); a zone's values are saved as
/// one (<see cref="OfZone"/>). DnG-AdK-Mapedit's "Overwrite current zone" (<c>Environment_preset_local_Click</c>) reads the
/// preset's second and third colour as its labels say, light and ambient, and its zone writer puts them in the original's order,
/// ambient and light, so a preset gives a zone there the two colours swapped against the map; the remake gives the zone the
/// colours it gives the map.
/// </para>
/// </summary>
[ModApi(Since = "0.3")]
public static class EnvironmentPresets
{
    /// <summary>
    /// The presets' kind (<see cref="EditorPresets"/>).
    /// </summary>
    public const string Kind = "environment";

    /// <summary>
    /// A preset's body from a <c>.bin</c>'s bytes: the environment's element (its zones left out), or null when the bytes are
    /// too short.
    /// </summary>
    public static XElement? FromBin(byte[] bytes)
    {
        if (EnvData.ParseBin(bytes) is not { } env) return null;
        env.Spheres.Clear();
        return env.ToXml();
    }

    /// <summary>
    /// Takes a preset's values into an environment, as the dialog's presets row does: into an hour of the map's day
    /// (<paramref name="hour"/> 0 or more), else into a zone (<paramref name="zone"/> 0 or more: its colours, shadow intensity and
    /// fog, which the zone then names all, as DnG-AdK-Mapedit's "Overwrite current zone"; a zone has no sky dome or sun of its own),
    /// else as the map's own values with the sky dome and the sun. In the Remake format (<paramref name="remake"/>) the additions the
    /// preset names come along into a zone or the map: the water, the sky's values and the weather, for the map also the day and the
    /// spells. False when the hour or the zone is not there.
    /// </summary>
    public static bool Take(EnvData env, EnvData preset, int zone = -1, int hour = -1, bool remake = true)
    {
        if (hour >= 0)
        {
            if (env.Extras.Day is not { } d || hour >= d.Hours.Count) return false;
            TakeValues(d.Hours[hour].Values, preset, sky: true);
            return true;
        }
        if (zone >= 0)
        {
            if (zone >= env.Spheres.Count) return false;
            var z = env.Spheres[zone].Env;
            TakeValues(z, preset, sky: false);
            z.Sets = EnvFields.All;
            if (remake) TakeExtras(z.Extras, preset.Extras, map: false);
            return true;
        }
        TakeValues(env, preset, sky: true);
        if (remake) TakeExtras(env.Extras, preset.Extras, map: true);
        return true;
    }

    /// <summary>
    /// A zone as a preset keeps it: the map's own values with what the zone names in their place (the sky dome and the sun the
    /// map's), the zone's water, sky values and weather over the map's; no zones, day or spells.
    /// </summary>
    public static EnvData OfZone(EnvData env, int zone)
    {
        var e = env.Clone();
        e.Spheres.Clear();
        e.Extras.Day = null;
        e.Extras.Spells = null;
        var z = env.Spheres[zone].Env;
        if ((z.Sets & EnvFields.Background) != 0) e.Background = (float[])z.Background.Clone();
        if ((z.Sets & EnvFields.Ambient) != 0) e.Ambient = (float[])z.Ambient.Clone();
        if ((z.Sets & EnvFields.LightColor) != 0) e.LightColor = (float[])z.LightColor.Clone();
        if ((z.Sets & EnvFields.Shadow) != 0) e.ShadowIntensity = z.ShadowIntensity;
        if ((z.Sets & EnvFields.Fog) != 0) e.Fog = (float[])z.Fog.Clone();
        TakeExtras(e.Extras, z.Extras, map: false);
        return e;
    }

    /// <summary>
    /// The original's values of <paramref name="from"/> into <paramref name="into"/>: the colours, the shadow intensity and the fog,
    /// with <paramref name="sky"/> also the sky dome and the sun's heading and elevation.
    /// </summary>
    public static void TakeValues(EnvData into, EnvData from, bool sky)
    {
        if (sky)
        {
            into.Skydome = from.Skydome;
            into.Heading = from.Heading;
            into.Elevation = from.Elevation;
        }
        into.Background = (float[])from.Background.Clone();
        into.Ambient = (float[])from.Ambient.Clone();
        into.LightColor = (float[])from.LightColor.Clone();
        into.ShadowIntensity = from.ShadowIntensity;
        into.Fog = (float[])from.Fog.Clone();
    }

    // the additions a preset names; the day and the spells only into the map's
    static void TakeExtras(EnvExtras into, EnvExtras from, bool map)
    {
        if (from.Water is { } w) into.Water = w;
        if (from.Weather is { } weather) into.Weather = weather;
        if (from.Zenith is { } z) into.Zenith = (float[])z.Clone();
        if (from.Exposure is { } x) into.Exposure = x;
        if (from.Sun is { } s) into.Sun = s;
        if (!map) return;
        if (from.Day is { } d) into.Day = d.Clone();
        if (from.Spells is { } sp) into.Spells = sp.Clone();
    }
}
