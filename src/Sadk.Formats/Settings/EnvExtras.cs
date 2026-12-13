using System.Globalization;
using System.Xml.Linq;

namespace Sadk.Formats.Settings;

/// <summary>
/// The remake's additions to an environment (docs/remake/map-editor.md §3.3, "Beyond the base game"), kept in the same
/// <c>world/environment.xml</c> as elements of their own beside <c>&lt;Values&gt;</c>, for the map and for each zone; the
/// original's <c>.bin</c> holds none of them (<see cref="EnvData.AsOriginal"/> drops them). A value that is null is not named: the
/// map then shows what its water look and the remake's sky give, a zone what the map has.
/// <list type="bullet">
/// <item><see cref="Water"/>: the water's base colour laid over the water look the map chose;</item>
/// <item><see cref="Weather"/>: rain, snow, dust, fog banks (a kind of the weather table), strength and wind;</item>
/// <item><see cref="Zenith"/>, <see cref="Exposure"/>, <see cref="Sun"/>: the sky's colour overhead, the picture's exposure, the
/// sun's disc;</item>
/// <item>the map's alone: <see cref="Day"/> (the hours of the day and the day's length) and <see cref="Spells"/> (when the weather
/// changes during a match).</item>
/// </list>
/// The original's editor has no page for the environment and its game no weather or running day (rendering.md "Day time", §3.13):
/// all of it is the remake's own.
/// <code><![CDATA[
/// <Water color="0.2 0.45 0.25" strength="0.8"/>
/// <Sky zenith="0.3 0.45 0.8" exposure="1.1" sun="4"/>
/// <Weather kind="rain" strength="0.6" wind="90" windSpeed="4"/>
/// <Day length="24" start="12">
///   <Hour hour="19" skydome="0" lightheading="250" lightelevation="12" background="…" lightambient="…" lightcolor="…"
///         shadowIntensity="0.6" fog="150 260"/>
/// </Day>
/// <Spells>
///   <Spell kind="rain" from="5" length="3" strength="0.8" wind="45" windSpeed="5"/>
///   <Random every="20" length="4" kinds="rain snow" strength="0.3 1" wind="6"/>
/// </Spells>
/// ]]></code>
/// </summary>
public sealed class EnvExtras
{
    /// <summary>
    /// The water's colour (red, green, blue, 0..1) and how strongly it covers the colour of the map's water look (0..1).
    /// </summary>
    public EnvWater? Water;

    /// <summary>
    /// The weather that stands while no spell runs (the map's) or inside the zone (a zone's).
    /// </summary>
    public EnvWeather? Weather;

    /// <summary>
    /// The sky's colour overhead (red, green, blue, gamma space as the environment's colours); null: the remake's gradient from the
    /// background colour.
    /// </summary>
    public float[]? Zenith;

    /// <summary>
    /// The picture's exposure (Godot's tone mapper; 1 changes nothing).
    /// </summary>
    public float? Exposure;

    /// <summary>
    /// The sun's disc in the sky, its size in degrees (0: none).
    /// </summary>
    public float? Sun;

    /// <summary>
    /// The day's hours and length (the map's only; a zone's is ignored).
    /// </summary>
    public EnvDay? Day;

    /// <summary>
    /// The weather's spells during a match (the map's only; a zone's is ignored).
    /// </summary>
    public EnvSpells? Spells;

    /// <summary>
    /// Whether nothing is named.
    /// </summary>
    public bool IsEmpty => Water is null && Weather is null && Zenith is null && Exposure is null && Sun is null && Day is null && Spells is null;

    /// <summary>
    /// A copy, nothing shared.
    /// </summary>
    public EnvExtras Clone() => new()
    {
        Water = Water, Weather = Weather, Zenith = (float[]?)Zenith?.Clone(), Exposure = Exposure, Sun = Sun,
        Day = Day?.Clone(), Spells = Spells?.Clone(),
    };

    /// <summary>
    /// Adds the elements of what is named to an environment's or a zone's element (after its <c>&lt;Values&gt;</c>).
    /// </summary>
    public void Write(XElement into)
    {
        if (Water is { } w) into.Add(new XElement("Water", new XAttribute("color", Floats(w.Red, w.Green, w.Blue)), new XAttribute("strength", Float(w.Strength))));
        if (Zenith is not null || Exposure is not null || Sun is not null)
        {
            var sky = new XElement("Sky");
            if (Zenith is { } z) sky.Add(new XAttribute("zenith", Floats(z)));
            if (Exposure is { } e) sky.Add(new XAttribute("exposure", Float(e)));
            if (Sun is { } s) sky.Add(new XAttribute("sun", Float(s)));
            into.Add(sky);
        }
        if (Weather is { } weather) into.Add(weather.ToXml("Weather"));
        if (Day is { } day) into.Add(day.ToXml());
        if (Spells is { } spells) into.Add(spells.ToXml());
    }

    /// <summary>
    /// What an environment's or a zone's element names of the additions (<see cref="Write"/>'s elements); an element that is
    /// absent leaves its value null.
    /// </summary>
    public static EnvExtras Read(XElement from)
    {
        var x = new EnvExtras();
        if (from.Element("Water") is { } w)
        {
            var c = Vec((string?)w.Attribute("color"), 3);
            x.Water = new EnvWater(c[0], c[1], c[2], Clamp01(Num(w, "strength", 1)));
        }
        if (from.Element("Sky") is { } sky)
        {
            if ((string?)sky.Attribute("zenith") is { } z) x.Zenith = Vec(z, 3);
            if (sky.Attribute("exposure") is not null) x.Exposure = Num(sky, "exposure", 1);
            if (sky.Attribute("sun") is not null) x.Sun = Num(sky, "sun", 0);
        }
        if (from.Element("Weather") is { } weather) x.Weather = EnvWeather.FromXml(weather);
        if (from.Element("Day") is { } day) x.Day = EnvDay.FromXml(day);
        if (from.Element("Spells") is { } spells) x.Spells = EnvSpells.FromXml(spells);
        return x;
    }

    internal static string Float(float f) => f.ToString("R", CultureInfo.InvariantCulture);
    internal static string Floats(params float[] f) => string.Join(' ', f.Select(Float));
    internal static float Num(XElement e, string name, float otherwise) =>
        (string?)e.Attribute(name) is { } v ? GameSettings.Floats(v) is { Length: > 0 } f ? f[0] : otherwise : otherwise;
    internal static float Clamp01(float v) => Math.Clamp(v, 0f, 1f);

    // a colour of n components; missing ones are 0
    internal static float[] Vec(string? text, int n)
    {
        var f = text is null ? [] : GameSettings.Floats(text);
        var r = new float[n];
        for (int i = 0; i < n && i < f.Length; i++) r[i] = f[i];
        return r;
    }
}

/// <summary>
/// The water's colour of an environment (<see cref="EnvExtras.Water"/>): red, green, blue (0..1) and the strength with which it
/// covers the water look's own colour (0: not at all, 1: wholly).
/// </summary>
public readonly record struct EnvWater(float Red, float Green, float Blue, float Strength);

/// <summary>
/// A weather (<see cref="EnvExtras.Weather"/>, a spell's): a kind of the weather table (<c>shaders/weather/weather.xml</c>, which
/// mods extend; the empty kind is clear sky), its strength 0..1, and the wind's heading in degrees (the light's convention: 0 along
/// the original's +z, 90 along +x) and speed in world units per second.
/// </summary>
public readonly record struct EnvWeather(string Kind, float Strength, float WindHeading = 0, float WindSpeed = 0)
{
    /// <summary>
    /// Clear sky: no kind, no strength.
    /// </summary>
    public static EnvWeather Clear => new("", 0);

    /// <summary>
    /// Whether it is clear sky.
    /// </summary>
    public bool IsClear => Kind.Length == 0 || Strength <= 0;

    internal XElement ToXml(string name) => new(name,
        new XAttribute("kind", Kind), new XAttribute("strength", EnvExtras.Float(Strength)),
        new XAttribute("wind", EnvExtras.Float(WindHeading)), new XAttribute("windSpeed", EnvExtras.Float(WindSpeed)));

    internal static EnvWeather FromXml(XElement e) => new((string?)e.Attribute("kind") ?? "", EnvExtras.Clamp01(EnvExtras.Num(e, "strength", 1)),
        EnvExtras.Num(e, "wind", 0), Math.Max(0, EnvExtras.Num(e, "windSpeed", 0)));
}

/// <summary>
/// The day of a map (<see cref="EnvExtras.Day"/>): the hours that set the light, the colours and the fog (<see cref="Hours"/>,
/// each in the form of the original's <c>daytimes.xml</c> key, <c>CEnviromentMgr::LoadDaytimes</c> S 00684130), how many minutes of
/// the match's clock a whole day lasts, and the hour a match starts at; or a fixed hour. The original loads its keys and never
/// runs them: <c>CEnviromentMgr::Update</c> S 00683d50 keeps the hour at <c>localtime</c> and never advances it, and
/// <c>GetDaytime</c> S 00684a20 is called by nobody but its table [known]; how the hours blend is the remake's own
/// (<c>Core.Game.Rendering.DayTime</c>).
/// </summary>
public sealed class EnvDay
{
    /// <summary>
    /// The length of a whole day in minutes of the match's clock; 0 or less: the hour stands at <see cref="Start"/>.
    /// </summary>
    public float Length;

    /// <summary>
    /// The hour a match starts at (0..24).
    /// </summary>
    public float Start;

    /// <summary>
    /// A fixed hour (0..24) the map always shows instead of a running day, or null.
    /// </summary>
    public float? Fixed;

    /// <summary>
    /// The hours, ordered by <see cref="EnvHour.Hour"/>; none: every hour shows the map's own values.
    /// </summary>
    public List<EnvHour> Hours { get; } = new();

    public EnvDay Clone()
    {
        var d = new EnvDay { Length = Length, Start = Start, Fixed = Fixed };
        foreach (var h in Hours) d.Hours.Add(h.Clone());
        return d;
    }

    /// <summary>
    /// Puts the hours in order of their hour (a later one of the same hour after an earlier).
    /// </summary>
    public void Sort()
    {
        var sorted = Hours.OrderBy(h => h.Hour).ToList();
        Hours.Clear();
        Hours.AddRange(sorted);
    }

    internal XElement ToXml()
    {
        var e = new XElement("Day", new XAttribute("length", EnvExtras.Float(Length)), new XAttribute("start", EnvExtras.Float(Start)));
        if (Fixed is { } f) e.Add(new XAttribute("fixed", EnvExtras.Float(f)));
        foreach (var h in Hours) e.Add(h.ToXml());
        return e;
    }

    internal static EnvDay FromXml(XElement e)
    {
        var d = new EnvDay { Length = EnvExtras.Num(e, "length", 0), Start = Wrap(EnvExtras.Num(e, "start", 0)) };
        if (e.Attribute("fixed") is not null) d.Fixed = Wrap(EnvExtras.Num(e, "fixed", 0));
        foreach (var h in e.Elements("Hour")) d.Hours.Add(EnvHour.FromXml(h));
        d.Sort();
        return d;
    }

    /// <summary>
    /// An hour brought into 0..24.
    /// </summary>
    public static float Wrap(float hour)
    {
        float h = hour % 24f;
        return h < 0 ? h + 24f : h;
    }
}

/// <summary>
/// One hour of a map's day (<see cref="EnvDay.Hours"/>): the hour and the environment's own values at it (the sky dome, the light's
/// heading and elevation, the colours, the shadow intensity, the fog), the fields of the original's day-time key
/// (<c>CEnviromentMgr::LoadDaytimes</c> S 00684130, 0x4c bytes: hour, background, skydome, elevation, heading, ambient, light colour,
/// shadow intensity, fog) under <c>local_enviroment.xml</c>'s names. [original-bug] S 00684130 asks for <c>lighteeading</c> where its
/// file says <c>lightheading</c> and so takes every key's heading from its elevation; the remake reads the heading it is given.
/// </summary>
public sealed class EnvHour
{
    /// <summary>
    /// The hour (0..24).
    /// </summary>
    public float Hour;

    /// <summary>
    /// The values at this hour (its <see cref="EnvData.Sets"/> is all; its zones are none).
    /// </summary>
    public EnvData Values = new();

    public EnvHour Clone() => new() { Hour = Hour, Values = Values.Clone() };

    internal XElement ToXml()
    {
        var v = Values;
        return new XElement("Hour", new XAttribute("hour", EnvExtras.Float(Hour)),
            new XAttribute("skydome", v.Skydome), new XAttribute("lightheading", v.Heading), new XAttribute("lightelevation", v.Elevation),
            new XAttribute("background", EnvExtras.Floats(v.Background)), new XAttribute("lightambient", EnvExtras.Floats(v.Ambient)),
            new XAttribute("lightcolor", EnvExtras.Floats(v.LightColor)), new XAttribute("shadowIntensity", EnvExtras.Float(v.ShadowIntensity)),
            new XAttribute("fog", EnvExtras.Floats(v.Fog)));
    }

    internal static EnvHour FromXml(XElement e)
    {
        int I(string n) => (int)EnvExtras.Num(e, n, 0);
        return new EnvHour
        {
            Hour = EnvDay.Wrap(EnvExtras.Num(e, "hour", 0)),
            Values = new EnvData
            {
                Skydome = I("skydome"), Heading = I("lightheading"), Elevation = I("lightelevation"),
                Background = EnvExtras.Vec((string?)e.Attribute("background"), 3), Ambient = EnvExtras.Vec((string?)e.Attribute("lightambient"), 3),
                LightColor = EnvExtras.Vec((string?)e.Attribute("lightcolor"), 3), ShadowIntensity = EnvExtras.Num(e, "shadowIntensity", 0),
                Fog = EnvExtras.Vec((string?)e.Attribute("fog"), 2),
            },
        };
    }
}

/// <summary>
/// When the weather changes during a match (<see cref="EnvExtras.Spells"/>): spells the map names (a weather from a minute of the
/// match's clock for some minutes), and spells that come at random (<see cref="Random"/>), drawn from the match's seed and never
/// from the simulation's random numbers (<c>Core.Game.Rendering.WeatherPlan</c>). A spell's weather stands in for the map's own
/// while it lasts; the zones keep theirs.
/// </summary>
public sealed class EnvSpells
{
    /// <summary>
    /// The spells the map names, in the order given.
    /// </summary>
    public List<EnvSpell> Fixed { get; } = new();

    /// <summary>
    /// The random spells, or null for none.
    /// </summary>
    public EnvRandomSpells? Random;

    public bool IsEmpty => Fixed.Count == 0 && Random is null;

    public EnvSpells Clone()
    {
        var s = new EnvSpells { Random = Random?.Clone() };
        s.Fixed.AddRange(Fixed);
        return s;
    }

    internal XElement ToXml()
    {
        var e = new XElement("Spells");
        foreach (var s in Fixed)
        {
            e.Add(new XElement("Spell", new XAttribute("from", EnvExtras.Float(s.From)), new XAttribute("length", EnvExtras.Float(s.Length)),
                s.Weather.ToXml("Spell").Attributes()));
        }
        if (Random is { } r)
            e.Add(new XElement("Random", new XAttribute("every", EnvExtras.Float(r.Every)), new XAttribute("length", EnvExtras.Float(r.Length)),
                new XAttribute("kinds", string.Join(' ', r.Kinds)), new XAttribute("strength", EnvExtras.Floats(r.MinStrength, r.MaxStrength)),
                new XAttribute("wind", EnvExtras.Float(r.Wind))));
        return e;
    }

    internal static EnvSpells FromXml(XElement e)
    {
        var s = new EnvSpells();
        foreach (var x in e.Elements("Spell"))
            s.Fixed.Add(new EnvSpell(Math.Max(0, EnvExtras.Num(x, "from", 0)), Math.Max(0, EnvExtras.Num(x, "length", 0)), EnvWeather.FromXml(x)));
        if (e.Element("Random") is { } r)
        {
            var strength = EnvExtras.Vec((string?)r.Attribute("strength") ?? "0.5 1", 2);
            var random = new EnvRandomSpells
            {
                Every = Math.Max(0, EnvExtras.Num(r, "every", 0)), Length = Math.Max(0, EnvExtras.Num(r, "length", 0)),
                MinStrength = EnvExtras.Clamp01(strength[0]), MaxStrength = EnvExtras.Clamp01(Math.Max(strength[0], strength[1])),
                Wind = Math.Max(0, EnvExtras.Num(r, "wind", 0)),
            };
            random.Kinds.AddRange(((string?)r.Attribute("kinds") ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            s.Random = random;
        }
        return s;
    }
}

/// <summary>
/// A spell the map names: from which minute of the match's clock, for how many minutes, which weather.
/// </summary>
public readonly record struct EnvSpell(float From, float Length, EnvWeather Weather);

/// <summary>
/// Spells that come at random (<see cref="EnvSpells.Random"/>): on average every <see cref="Every"/> minutes one of
/// <see cref="Kinds"/> for about <see cref="Length"/> minutes, its strength between the two given, its wind from any side.
/// </summary>
public sealed class EnvRandomSpells
{
    /// <summary>
    /// The minutes from the end of one random spell to the start of the next, on average (each gap half to one and a half of it).
    /// </summary>
    public float Every;

    /// <summary>
    /// A random spell's minutes, on average (each half to one and a half of it).
    /// </summary>
    public float Length;

    /// <summary>
    /// The kinds a random spell is drawn from (equally likely).
    /// </summary>
    public List<string> Kinds { get; } = new();

    public float MinStrength, MaxStrength = 1;

    /// <summary>
    /// The strongest wind of a random spell, in world units per second (each drawn from 0 to it, from any side).
    /// </summary>
    public float Wind;

    public EnvRandomSpells Clone()
    {
        var r = new EnvRandomSpells { Every = Every, Length = Length, MinStrength = MinStrength, MaxStrength = MaxStrength, Wind = Wind };
        r.Kinds.AddRange(Kinds);
        return r;
    }
}
