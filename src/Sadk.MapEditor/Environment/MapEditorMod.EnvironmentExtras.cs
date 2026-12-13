using Core.Game.Rendering;
using Sadk.Engine.Intents;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The environment's remake additions as intents (docs/remake/map-editor.md §3.3; for script flows and mods, each change one undo
/// step as in Edit, Environment): the water's colour and the weather of the map or a zone, a spell, the day, an hour from a preset
/// or the shown light, a preset taken as the map's values, and the minute of a match the view shows. In the Original format they
/// change nothing (what only the Remake format holds is greyed there).
/// </summary>
public sealed partial class MapEditorMod
{
    EnvironmentState? ExtrasState(out EditorContext? context)
    {
        context = View?.Context;
        if (context is null || context.Session.Format == MapFormat.Original) return null;
        return EnvironmentView.Of(context).State;
    }

    // the map's additions (zone −1) or a zone's
    static void OnTarget(EnvData e, int zone, Action<EnvExtras> change)
    {
        if (zone < 0) change(e.Extras);
        else if (zone < e.Spheres.Count) change(e.Spheres[zone].Env.Extras);
    }

    /// <summary>
    /// <c>core.mapeditor.environment.water {r, g, b, strength?, zone?}</c>: the water's colour of the map (<c>zone</c> −1, the
    /// default) or of a zone (its index from 0); a strength of 0 or less takes it away.
    /// </summary>
    [Handler("core.mapeditor.environment.water")]
    void SetEnvWater(EnvWaterParams p)
    {
        if (ExtrasState(out _) is not { } state) return;
        state.Change("!core.mapeditor.environment.step.water", e => OnTarget(e, p.Zone,
            x => x.Water = p.Strength <= 0 ? null : new EnvWater(p.R, p.G, p.B, Math.Min(1, p.Strength))));
    }

    /// <summary>
    /// <c>core.mapeditor.environment.weather {kind, strength?, wind?, windSpeed?, zone?}</c>: the standing weather of the map or a
    /// zone (a kind of the weather table); an empty kind takes it away.
    /// </summary>
    [Handler("core.mapeditor.environment.weather")]
    void SetEnvWeather(EnvWeatherParams p)
    {
        if (ExtrasState(out _) is not { } state) return;
        state.Change("!core.mapeditor.environment.step.weathernamed", e => OnTarget(e, p.Zone,
            x => x.Weather = p.Kind.Length == 0 ? null : new EnvWeather(p.Kind, Math.Clamp(p.Strength, 0, 1), p.Wind, Math.Max(0, p.WindSpeed))));
    }

    /// <summary>
    /// <c>core.mapeditor.environment.spell {kind, from, length, strength?, wind?, windSpeed?}</c>: a spell added to the map's
    /// (minutes of the match's clock).
    /// </summary>
    [Handler("core.mapeditor.environment.spell")]
    void AddEnvSpell(EnvSpellParams p)
    {
        if (ExtrasState(out _) is not { } state) return;
        state.Change("!core.mapeditor.environment.step.addspell", e => (e.Extras.Spells ??= new EnvSpells()).Fixed.Add(
            new EnvSpell(Math.Max(0, p.From), Math.Max(0, p.Length), new EnvWeather(p.Kind, Math.Clamp(p.Strength, 0, 1), p.Wind, Math.Max(0, p.WindSpeed)))));
    }

    /// <summary>
    /// <c>core.mapeditor.environment.day {length?, start?, fixed?, off?}</c>: the map's day (its hours kept): its length in minutes,
    /// the hour it starts at, a fixed hour (−1: none); <c>off</c> takes the day away.
    /// </summary>
    [Handler("core.mapeditor.environment.day")]
    void SetEnvDay(EnvDayParams p)
    {
        if (ExtrasState(out var c) is not { } state) return;
        state.Change("!core.mapeditor.environment.step.dayon", e =>
        {
            if (p.Off)
            {
                e.Extras.Day = null;
                return;
            }
            var d = e.Extras.Day ??= new EnvDay { Length = 24, Start = c!.Render.GameSettings().LocalTime };
            if (p.Length >= 0) d.Length = p.Length;
            if (p.Start >= 0) d.Start = EnvDay.Wrap(p.Start);
            d.Fixed = p.Fixed >= 0 ? EnvDay.Wrap(p.Fixed) : null;
        });
    }

    /// <summary>
    /// <c>core.mapeditor.environment.hour {hour, preset?}</c>: an hour of the map's day (made with the game's start hour and 24
    /// minutes when the map has none) with the values of an environment preset (its id: <c>Autumn</c>, a user's preset), or with the
    /// light the map has at that hour; an hour already there is replaced.
    /// </summary>
    [Handler("core.mapeditor.environment.hour")]
    void AddEnvHour(EnvHourParams p)
    {
        if (ExtrasState(out var c) is not { } state) return;
        float hour = EnvDay.Wrap(p.Hour);
        EnvData values;
        if (p.Preset.Length > 0)
        {
            if (c!.Presets(EnvironmentPresets.Kind).Get(p.Preset)?.Body is not { } body || body.Element("Values") is null) return;
            values = EnvData.FromXml(body);
            values.Spheres.Clear();
            values.Extras = new EnvExtras();
        }
        else
        {
            var at = DayTime.At(state.Env, state.Env.Extras.Day, hour).Env;
            values = new EnvData
            {
                Skydome = at.Skydome, Heading = at.Heading, Elevation = at.Elevation, Background = (float[])at.Background.Clone(),
                Ambient = (float[])at.Ambient.Clone(), LightColor = (float[])at.LightColor.Clone(), ShadowIntensity = at.ShadowIntensity,
                Fog = (float[])at.Fog.Clone(),
            };
        }
        state.Change("!core.mapeditor.environment.step.addhour", e =>
        {
            var d = e.Extras.Day ??= new EnvDay { Length = 24, Start = c!.Render.GameSettings().LocalTime };
            d.Hours.RemoveAll(h => MathF.Abs(h.Hour - hour) < 0.01f);
            d.Hours.Add(new EnvHour { Hour = hour, Values = values });
            d.Sort();
        });
    }

    /// <summary>
    /// <c>core.mapeditor.environment.preset {id}</c>: an environment preset's values taken as the map's own, as the dialog's
    /// presets row takes them (the zones stay).
    /// </summary>
    [Handler("core.mapeditor.environment.preset")]
    void TakeEnvPreset(EnvPresetParams p)
    {
        if (View?.Context is not { } c || c.Presets(EnvironmentPresets.Kind).Get(p.Id)?.Body is not { } body || body.Element("Values") is null) return;
        var preset = EnvData.FromXml(body);
        EnvironmentView.Of(c).State.Change("!core.mapeditor.environment.step.preset", e =>
        {
            e.Skydome = preset.Skydome;
            e.Heading = preset.Heading;
            e.Elevation = preset.Elevation;
            e.Background = (float[])preset.Background.Clone();
            e.Ambient = (float[])preset.Ambient.Clone();
            e.LightColor = (float[])preset.LightColor.Clone();
            e.ShadowIntensity = preset.ShadowIntensity;
            e.Fog = (float[])preset.Fog.Clone();
        });
    }

    /// <summary>
    /// <c>core.mapeditor.environment.preview {minute}</c>: the minute of a match the map view shows (the day's hour and the spells'
    /// weather then).
    /// </summary>
    [Handler("core.mapeditor.environment.preview")]
    void PreviewEnv(EnvPreviewParams p)
    {
        if (View?.Context is { } c) EnvironmentView.Of(c).PreviewMinute = p.Minute;
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.environment.water</c>: the colour, its strength (0: none) and the zone (−1: the map).
/// </summary>
public sealed record EnvWaterParams(float R, float G, float B, float Strength = 1, int Zone = -1);

/// <summary>
/// The parameters of <c>core.mapeditor.environment.weather</c>: the kind (empty: none), strength, wind and the zone (−1: the map).
/// </summary>
public sealed record EnvWeatherParams(string Kind = "", float Strength = 0.5f, float Wind = 0, float WindSpeed = 0, int Zone = -1);

/// <summary>
/// The parameters of <c>core.mapeditor.environment.spell</c>: the weather, from which minute, for how many.
/// </summary>
public sealed record EnvSpellParams(string Kind, float From, float Length, float Strength = 0.7f, float Wind = 0, float WindSpeed = 0);

/// <summary>
/// The parameters of <c>core.mapeditor.environment.day</c>: the length in minutes, the start hour, a fixed hour (−1 each: as it
/// is, none), or <c>off</c>.
/// </summary>
public sealed record EnvDayParams(float Length = -1, float Start = -1, float Fixed = -1, bool Off = false);

/// <summary>
/// The parameters of <c>core.mapeditor.environment.hour</c>: the hour and the preset's id (empty: the light shown at that hour).
/// </summary>
public sealed record EnvHourParams(float Hour, string Preset = "");

/// <summary>
/// The parameters of <c>core.mapeditor.environment.preset</c>: the preset's id.
/// </summary>
public sealed record EnvPresetParams(string Id);

/// <summary>
/// The parameters of <c>core.mapeditor.environment.preview</c>: the minute of a match.
/// </summary>
public sealed record EnvPreviewParams(float Minute);
