using System.Globalization;
using System.Text;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Mods;

namespace Core.MapEditor;

/// <summary>
/// The choices the editor keeps between editor sessions and runs (docs/remake/map-editor.md §2, "The user's choices"; the
/// maintainer's tester, 2026-12-13): the View menu's overlays and regions and every mode's options (radius, strength, probability,
/// Mirror's symmetry, …), each under a key, all of them in one setting of the user's profile (<see cref="EditorSettings.Choices"/>).
/// <para>
/// An option is kept by naming it once, with a getter and a setter (<see cref="Keep(string, Func{string?}, Action{string})"/>): its
/// stored value is set at once, and what the getter says is written back while the editor is open (<see cref="Flush"/>, a few
/// times a minute when something changed) and when it closes. A mode keeps its options so, without code of its own to read or
/// write them; core.mapeditor names its own in <see cref="EditorSettings.KeepTools"/>. A mod keeps its mode's options the same
/// way when an editor opens, under keys that begin with its id; a key nobody names in a run stays stored as it was:
/// </para>
/// <code><![CDATA[
/// ctx.Register(MapEditorParts.Hooks, "mymod.beacons", new EditorHook(c => c.Memory.Keep("mymod.beacons.height", () => Height, v => Height = v)));
/// ]]></code>
/// </summary>
[ModApi(Since = "0.3")]
public sealed class ToolMemory
{
    readonly ModSettings? settings;
    readonly SortedDictionary<string, string> values = new(StringComparer.Ordinal);
    readonly List<(string Key, Func<string?> Get)> kept = new();
    string written;

    /// <summary>
    /// The choices stored in <paramref name="settings"/> (none when it is null or does not declare
    /// <see cref="EditorSettings.Choices"/>: then nothing is kept).
    /// </summary>
    public ToolMemory(ModSettings? settings)
    {
        this.settings = settings;
        written = settings is not null ? EditorSettings.Text(settings, EditorSettings.Choices) : "";
        foreach (var (key, value) in Parse(written)) values[key] = value;
    }

    /// <summary>
    /// The stored value of a key, or null.
    /// </summary>
    public string? this[string key] => values.TryGetValue(key, out var v) ? v : null;

    /// <summary>
    /// The keys named in this editor (<see cref="Keep(string, Func{string?}, Action{string})"/>), in the order they were named.
    /// </summary>
    public IEnumerable<string> Kept => kept.Select(k => k.Key);

    /// <summary>
    /// Keeps an option: its stored value, if any, goes to <paramref name="set"/> now; from then on <paramref name="get"/> says what is
    /// stored (null: nothing, the key's stored value goes). Naming a key again replaces the getter.
    /// </summary>
    public void Keep(string key, Func<string?> get, Action<string> set)
    {
        if (values.TryGetValue(key, out var v))
        {
            try { set(v); }
            catch (Exception e) when (e is FormatException or ArgumentException or InvalidOperationException)
            {
                GD.PushWarning($"core.mapeditor: the kept choice {key}={v}: {e.Message}");
            }
        }
        kept.RemoveAll(k => k.Key == key);
        kept.Add((key, get));
    }

    /// <summary>
    /// Keeps a yes-or-no option (stored as <c>1</c> or <c>0</c>).
    /// </summary>
    public void Keep(string key, Func<bool> get, Action<bool> set) =>
        Keep(key, () => get() ? "1" : "0", v => set(v is "1" or "true"));

    /// <summary>
    /// Keeps a whole-number option.
    /// </summary>
    public void Keep(string key, Func<int> get, Action<int> set) =>
        Keep(key, () => get().ToString(CultureInfo.InvariantCulture), v =>
        {
            if (int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n)) set(n);
        });

    /// <summary>
    /// Keeps a number option.
    /// </summary>
    public void Keep(string key, Func<float> get, Action<float> set) =>
        Keep(key, () => get().ToString("R", CultureInfo.InvariantCulture), v =>
        {
            if (float.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) && float.IsFinite(n)) set(n);
        });

    /// <summary>
    /// Keeps an option of an enumeration (stored by its name).
    /// </summary>
    public void Keep<T>(string key, Func<T> get, Action<T> set) where T : struct, Enum =>
        Keep(key, () => get().ToString(), v =>
        {
            if (Enum.TryParse<T>(v, true, out var e) && Enum.IsDefined(e)) set(e);
        });

    /// <summary>
    /// Stores a value now, for a choice without a getter to ask later (null takes the key's value away); written with the next
    /// <see cref="Flush"/>.
    /// </summary>
    public void Put(string key, string? value)
    {
        if (value is null) values.Remove(key);
        else values[key] = value;
    }

    /// <summary>
    /// Asks every kept option for its value and writes the choices into the profile when they changed (one write for all).
    /// </summary>
    public void Flush()
    {
        foreach (var (key, get) in kept)
        {
            string? v;
            try { v = get(); }
            catch (Exception e) when (e is ObjectDisposedException or InvalidOperationException or NullReferenceException)
            {
                continue;
            }
            Put(key, v);
        }
        var text = Format(values);
        if (text == written || settings is null || !settings.Has(EditorSettings.Choices)) return;
        written = text;
        settings.Set(EditorSettings.Choices, text);
    }

    /// <summary>
    /// The stored form: one <c>key=value</c> line per choice in key order, the value escaped as in a URI
    /// (<see cref="Uri.EscapeDataString(string)"/>), so any text survives.
    /// </summary>
    public static string Format(IEnumerable<KeyValuePair<string, string>> choices)
    {
        var text = new StringBuilder();
        foreach (var (key, value) in choices.OrderBy(c => c.Key, StringComparer.Ordinal))
        {
            if (key.Length == 0 || key.Contains('=') || key.Contains('\n')) continue;
            if (text.Length > 0) text.Append('\n');
            text.Append(key).Append('=').Append(Uri.EscapeDataString(value));
        }
        return text.ToString();
    }

    /// <summary>
    /// The choices of the stored form (<see cref="Format"/>); a malformed line is skipped.
    /// </summary>
    public static IEnumerable<(string Key, string Value)> Parse(string text)
    {
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = line.IndexOf('=');
            if (eq <= 0) continue;
            string value;
            try { value = Uri.UnescapeDataString(line[(eq + 1)..]); }
            catch (UriFormatException) { continue; }
            yield return (line[..eq], value);
        }
    }
}
