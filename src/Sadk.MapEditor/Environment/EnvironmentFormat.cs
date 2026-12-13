using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// What the Original format does with the open map's environment (docs/remake/map-editor.md §3.3, §6.4): the original's <c>.bin</c>
/// holds the sky dome, the light, the colours, the fog and round zones that name every value and blend linearly; the remake's parts
/// (partial zones, the smooth blend, the water's colour, the weather and its spells, the day, the sky's values) are listed by Set
/// map format (<see cref="Notes"/>) and taken off the open environment in the same undo step as the change of format
/// (<see cref="ToOriginal"/>), so the view shows what Save writes.
/// </summary>
[ModApi(Since = "0.3")]
public static class EnvironmentFormat
{
    /// <summary>
    /// The remake's parts of an environment, each a text key with its argument (how many), as Set map format lists them.
    /// </summary>
    public static List<(string Key, string Argument)> Notes(EnvData? env)
    {
        var notes = new List<(string, string)>();
        if (env is null) return notes;
        void Count(string key, int n)
        {
            if (n > 0) notes.Add((key, n.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        }
        var all = new[] { env.Extras }.Concat(env.Spheres.Select(s => s.Env.Extras)).ToList();
        Count("!core.mapeditor.format.note.env.partial", env.Spheres.Count(s => s.Env.Sets != EnvFields.All));
        Count("!core.mapeditor.format.note.env.smooth", env.Spheres.Count(s => s.Blend != EnvBlend.Linear));
        Count("!core.mapeditor.format.note.env.water", all.Count(x => x.Water is not null));
        Count("!core.mapeditor.format.note.env.weather", all.Count(x => x.Weather is not null));
        Count("!core.mapeditor.format.note.env.spells", (env.Extras.Spells?.Fixed.Count ?? 0) + (env.Extras.Spells?.Random is null ? 0 : 1));
        Count("!core.mapeditor.format.note.env.day", env.Extras.Day is { } d ? Math.Max(1, d.Hours.Count) : 0);
        Count("!core.mapeditor.format.note.env.sky", all.Count(x => x.Zenith is not null || x.Exposure is not null || x.Sun is not null));
        return notes;
    }

    /// <summary>
    /// Puts the environment as the Original format holds it (<see cref="EnvData.AsOriginal"/>) in place of the session's open one,
    /// as a step of the history (it joins an edit of the world that is open, Set map format's); false when there is nothing to
    /// take off.
    /// </summary>
    public static bool ToOriginal(EditorSession session) =>
        session.Environment is { Env.HasRemakeParts: true } state && state.Replace("!core.mapeditor.environment.step.original", state.Env.AsOriginal());
}
