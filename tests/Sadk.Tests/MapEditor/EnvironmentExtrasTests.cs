using Core.Game.Editing;
using Core.Game.Rendering;
using Core.MapEditor;
using Sadk.Formats.Settings;
using Xunit;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// The environment's remake additions (docs/remake/map-editor.md §3.3 "Beyond the base game", renderer.md §11.3): the water's
/// colour, the weather and its spells, the day's hours, the sky's values in <c>world/environment.xml</c>, read and written to the
/// same bytes, undone to the byte, dropped by the Original format; the day's hours on the match's clock, the spells the same from
/// the same seed, the additions blended over the zones and the water's colour baked over the map.
/// </summary>
public sealed class EnvironmentExtrasTests
{
    static EnvData Env(float v) => new()
    {
        Skydome = 2, Heading = 55, Elevation = 50,
        Background = [v, v, 1], Ambient = [v, 0.5f, v], LightColor = [0.9375f, v, 0.781f], ShadowIntensity = 0.9f, Fog = [100, 200],
    };

    static EnvData WithExtras()
    {
        var env = Env(0.2f);
        env.Extras.Water = new EnvWater(0.1f, 0.3f, 0.5f, 0.75f);
        env.Extras.Zenith = [0.3f, 0.4f, 0.9f];
        env.Extras.Exposure = 1.25f;
        env.Extras.Sun = 4;
        env.Extras.Weather = new EnvWeather("rain", 0.4f, 90, 3);
        var day = new EnvDay { Length = 24, Start = 12 };
        var evening = new EnvHour { Hour = 19, Values = Env(0.8f) };
        evening.Values.Heading = 250;
        evening.Values.Elevation = 12;
        day.Hours.Add(new EnvHour { Hour = 6, Values = Env(0.4f) });
        day.Hours.Add(evening);
        env.Extras.Day = day;
        var spells = new EnvSpells { Random = new EnvRandomSpells { Every = 20, Length = 4, MinStrength = 0.3f, MaxStrength = 1, Wind = 6 } };
        spells.Random.Kinds.AddRange(["rain", "snow"]);
        spells.Fixed.Add(new EnvSpell(5, 3, new EnvWeather("snow", 0.8f, 45, 5)));
        env.Extras.Spells = spells;
        var marsh = new EnvData { Sets = EnvFields.None };
        marsh.Extras.Water = new EnvWater(0.1f, 0.6f, 0.2f, 1);
        marsh.Extras.Weather = new EnvWeather("fog", 0.7f);
        env.Spheres.Add(new EnvSphere(-200, 150, 100, 200, marsh, EnvBlend.Smooth));
        env.Spheres.Add(new EnvSphere(300, 50, 40, 90, Env(0.6f)));
        return env;
    }

    [Fact]
    public void TheAdditionsAreReadAndWrittenToTheSameBytes()
    {
        var env = WithExtras();
        var bytes = EnvironmentState.Xml(env.ToXml());
        var back = EnvData.FromXml(System.Xml.Linq.XDocument.Load(new MemoryStream(bytes)).Root!);
        Assert.Equal(bytes, EnvironmentState.Xml(back.ToXml()));
        Assert.Equal(env.Extras.Water, back.Extras.Water);
        Assert.Equal(1.25f, back.Extras.Exposure);
        Assert.Equal(2, back.Extras.Day!.Hours.Count);
        Assert.Equal(250, back.Extras.Day.Hours[1].Values.Heading);
        Assert.Equal(["rain", "snow"], back.Extras.Spells!.Random!.Kinds);
        Assert.Equal(new EnvWeather("snow", 0.8f, 45, 5), back.Extras.Spells.Fixed[0].Weather);
        Assert.Equal(EnvFields.None, back.Spheres[0].Env.Sets);
        Assert.Equal(new EnvWeather("fog", 0.7f), back.Spheres[0].Env.Extras.Weather);
        Assert.True(back.HasRemakeParts);
    }

    [Fact]
    public void AFileWithoutAdditionsIsWrittenAsBefore()
    {
        var env = Env(0.3f);
        env.Spheres.Add(new EnvSphere(1, 2, 3, 4, Env(0.4f)));
        var xml = env.ToXml();
        Assert.Equal(["Values", "Sphere"], xml.Elements().Select(e => e.Name.LocalName));
        Assert.Equal(["Values"], xml.Element("Sphere")!.Elements().Select(e => e.Name.LocalName));
        Assert.True(env.Extras.IsEmpty);
        Assert.False(env.HasRemakeParts);
    }

    [Fact]
    public void TheOriginalFormatDropsTheAdditions()
    {
        var env = WithExtras();
        var original = env.AsOriginal();
        Assert.True(original.Extras.IsEmpty);
        Assert.All(original.Spheres, s => Assert.True(s.Env.Extras.IsEmpty));
        Assert.False(original.HasRemakeParts);
        // the marsh named no value of the original's: it carries the map's
        Assert.Equal(env.Background, original.Spheres[0].Env.Background);
        // the .bin holds what it held, and the package of an Original-format map keeps nothing of the additions
        Assert.Equal(EnvDataBin.Write(original), EnvDataBin.Write(env));
        var kept = OriginalFiles.Environment(EnvironmentState.Xml(env.ToXml()));
        Assert.Equal(EnvironmentState.Xml(original.ToXml()), kept);
    }

    [Fact]
    public void AChangeOfAnAdditionIsOneStepUndoneToTheByte()
    {
        var history = new EditHistory(null!);
        var state = new EnvironmentState(history, WithExtras(), own: true);
        var before = state.FileBytes();
        Assert.True(state.Change("water", e => e.Spheres[0].Env.Extras.Water = new EnvWater(0, 0.2f, 0.1f, 0.5f)));
        Assert.True(state.Change("spell", e => e.Extras.Spells!.Fixed.Add(new EnvSpell(30, 2, new EnvWeather("dust", 1)))));
        Assert.True(state.Change("hour", e => e.Extras.Day!.Hours.RemoveAt(0)));
        Assert.NotEqual(before, state.FileBytes());
        history.UndoEntry();
        history.UndoEntry();
        history.UndoEntry();
        Assert.Equal(before, state.FileBytes());
        history.RedoEntry();
        Assert.Equal(new EnvWater(0, 0.2f, 0.1f, 0.5f), state.Env.Spheres[0].Env.Extras.Water);
    }

    [Fact]
    public void TheDayRunsOnTheMatchsClock()
    {
        var day = new EnvDay { Length = 24, Start = 12 };
        Assert.Equal(12f, DayTime.HourAt(day, 0));
        Assert.Equal(13f, DayTime.HourAt(day, 60), 3);                 // a minute of the match is an hour of a 24-minute day
        Assert.Equal(0f, DayTime.HourAt(day, 12 * 60), 3);              // the day wraps
        day.Fixed = 19;
        Assert.Equal(19f, DayTime.HourAt(day, 1234));
        Assert.Equal(5f, DayTime.HourAt(new EnvDay { Length = 0, Start = 5 }, 9999));
    }

    [Fact]
    public void TheHoursBlendAndTheZonesStay()
    {
        var env = WithExtras();
        var day = env.Extras.Day!;
        var at6 = DayTime.At(env, day, 6);
        Assert.Equal(day.Hours[0].Values.Background, at6.Env.Background);
        // half way from 6 to 19: the colours halfway, the heading the short way round (55 to 250: back through 332.5)
        var mid = DayTime.At(env, day, 12.5f);
        Assert.Equal(0.6f, mid.Env.Background[0], 4);
        Assert.Equal(55 + (250 - 55 - 360) * 0.5f, mid.Heading, 3);
        Assert.Equal(31f, mid.Elevation, 3);
        // after the last hour the day wraps to the first: at 0:30, 5.5 of the 11 hours from 19 to 6
        var night = DayTime.At(env, day, 0.5f);
        Assert.Equal(0.6f, night.Env.Background[0], 4);
        Assert.Same(env.Spheres[0], night.Env.Spheres[0]);
        Assert.Same(env.Extras, night.Env.Extras);
        // without hours the map's own
        Assert.Same(env, DayTime.At(env, new EnvDay(), 3).Env);
    }

    [Fact]
    public void TheSpellsAreTheSameFromTheSameSeed()
    {
        var spells = WithExtras().Extras.Spells!;
        var id = new byte[16];
        id[3] = 7;
        ulong seed = WeatherPlan.SeedOf(0x5432ACE0, 0, 0, id);
        Assert.Equal(seed, WeatherPlan.SeedOf(0x5432ACE0, 0, 0, id));
        Assert.NotEqual(seed, WeatherPlan.SeedOf(0x5432ACE0, 1, 0, id));
        // every offline match its own weather: the match's seed changes the draw
        Assert.NotEqual(seed, WeatherPlan.SeedOf(0x5432ACE0, 0, 0x1234, id));
        Assert.NotEqual(new WeatherPlan(spells, seed).RandomUntil(600), new WeatherPlan(spells, WeatherPlan.SeedOf(0x5432ACE0, 0, 0x1234, id)).RandomUntil(600));
        var a = new WeatherPlan(spells, seed).RandomUntil(600);
        var b = new WeatherPlan(spells, seed);
        // asked in another order (a later minute first), the same spells
        Assert.Null(b.SpellAt(-1, out _));
        b.SpellAt(400, out _);
        Assert.Equal(a, b.RandomUntil(600));
        Assert.NotEqual(a, new WeatherPlan(spells, seed + 1).RandomUntil(600));
        Assert.True(a.Count > 10);
        Assert.All(a, s => Assert.Contains(s.Weather.Kind, new[] { "rain", "snow" }));
        Assert.All(a, s => Assert.InRange(s.Weather.Strength, 0.3f, 1f));
        // the map's spell wins: snow from minute 5 for 3, faded in over half a minute
        var plan = new WeatherPlan(spells, seed);
        Assert.Equal("snow", plan.SpellAt(6, out float fade)!.Value.Kind);
        Assert.Equal(1f, fade);
        plan.SpellAt(5.25, out fade);
        Assert.Equal(0.5f, fade, 3);
        // a spell from the match's start is there at once and fades out only
        var start = new EnvSpells();
        start.Fixed.Add(new EnvSpell(0, 2, new EnvWeather("rain", 1)));
        var fromStart = new WeatherPlan(start, 7);
        fromStart.SpellAt(0, out fade);
        Assert.Equal(1f, fade);
        fromStart.SpellAt(1.75, out fade);
        Assert.Equal(0.5f, fade, 3);
    }

    [Fact]
    public void TheAdditionsBlendOverTheZones()
    {
        var env = WithExtras();
        // inside the marsh: its fog and its water, the map's rain gone
        var inside = MapExtras.At(env, -200, 150, mix => MapExtras.MapWeather(mix, env, null, 0));
        Assert.Equal(0.7f, inside.Weather.Kinds["fog"], 4);
        Assert.False(inside.Weather.Kinds.ContainsKey("rain") && inside.Weather.Kinds["rain"] > 0);
        Assert.Equal(1.25f, inside.Exposure, 4);                         // the marsh names no exposure: the map's
        // far from every zone: the map's
        var outside = MapExtras.At(env, 5000, 5000, mix => MapExtras.MapWeather(mix, env, null, 0));
        Assert.Equal(0.4f, outside.Weather.Kinds["rain"], 4);
        Assert.Equal(1f, outside.Zenith.W);
        Assert.Equal(4f, outside.Sun);
    }

    [Fact]
    public void TheWaterColourIsBakedWhereTheZonesAre()
    {
        if (!Sadk.Tests.Simulation.MatchKit.Available) return;
        var g = new MapGeometry(Sadk.Tests.Simulation.MatchKit.Map("MP_2P_steinfjord").Map, (1.5f, 0.001f, 1.2990375f));
        var env = Env(0.2f);
        Assert.Null(MapExtras.WaterTint(env, g));
        var (x0, x1, gz0, gz1) = g.Extent;
        float cx = (x0 + x1) / 2, cz = -(gz0 + gz1) / 2, r = (x1 - x0) / 10;
        var marsh = new EnvData { Sets = EnvFields.None };
        marsh.Extras.Water = new EnvWater(0, 1, 0, 1);
        env.Spheres.Add(new EnvSphere(cx, cz, r, r, marsh));
        var bake = MapExtras.WaterTint(env, g)!;
        var centre = bake.At(cx, cz);
        Assert.Equal(255, centre.G);
        Assert.Equal(255, centre.A);
        Assert.Equal(0, bake.At(x0 + 1, cz).A);                          // outside the zone the look's own colour
    }
}
