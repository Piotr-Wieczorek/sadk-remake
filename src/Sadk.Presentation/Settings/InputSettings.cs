using Sadk.Engine;
using System.Xml.Linq;
using Godot;
using Sadk.Engine.Settings;

namespace Sadk.Presentation.Settings;

/// <summary>
/// One key or mouse button of an input action as <c>settings.xml</c> keeps it: <c>&lt;Key code="W"/&gt;</c> (Godot's
/// <c>Key</c> names; a key by its place on the keyboard unless <c>physical="false"</c>; <c>shift</c>, <c>ctrl</c>,
/// <c>alt</c>, <c>meta</c> when held with it) or <c>&lt;Mouse button="WheelUp"/&gt;</c> (Godot's <c>MouseButton</c> names).
/// An element of another kind (written by a newer version) is kept as it is and binds nothing here.
/// </summary>
public sealed record InputBinding
{
    /// <summary>
    /// The element's name: <c>Key</c>, <c>Mouse</c>, or what a newer version wrote.
    /// </summary>
    public required string Kind { get; init; }

    /// <summary>
    /// The key's or button's name.
    /// </summary>
    public string Code { get; init; } = "";

    /// <summary>
    /// A key by its place on the keyboard (Godot's physical keycode), so W A S D stay where they are on any layout.
    /// </summary>
    public bool Physical { get; init; } = true;

    public bool Shift { get; init; }
    public bool Ctrl { get; init; }
    public bool Alt { get; init; }
    public bool Meta { get; init; }

    // an element of a kind this version does not know, written back unchanged
    XElement? unknown;

    /// <summary>
    /// A key binding.
    /// </summary>
    public static InputBinding OfKey(Key key, bool physical = true) => new() { Kind = "Key", Code = key.ToString(), Physical = physical };

    /// <summary>
    /// A mouse button binding.
    /// </summary>
    public static InputBinding OfMouse(MouseButton button) => new() { Kind = "Mouse", Code = button.ToString() };

    /// <summary>
    /// Reads a binding element; false (with the reason) for a key or button name that is not Godot's.
    /// </summary>
    public static bool TryRead(XElement e, out InputBinding binding, out string? why)
    {
        why = null;
        bool Flag(string name) => string.Equals((string?)e.Attribute(name), "true", StringComparison.OrdinalIgnoreCase);
        switch (e.Name.LocalName)
        {
            case "Key":
                var code = ((string?)e.Attribute("code") ?? "").Trim();
                binding = new InputBinding
                {
                    Kind = "Key", Code = code, Physical = !string.Equals((string?)e.Attribute("physical"), "false", StringComparison.OrdinalIgnoreCase),
                    Shift = Flag("shift"), Ctrl = Flag("ctrl"), Alt = Flag("alt"), Meta = Flag("meta"),
                };
                if (!TryEnum<Key>(code, out _)) why = $"<Key code=\"{code}\"> names no key";
                break;
            case "Mouse":
                var button = ((string?)e.Attribute("button") ?? "").Trim();
                binding = new InputBinding { Kind = "Mouse", Code = button };
                if (!TryEnum<MouseButton>(button, out _)) why = $"<Mouse button=\"{button}\"> names no mouse button";
                break;
            default:
                binding = new InputBinding { Kind = e.Name.LocalName, unknown = new XElement(e) };
                break;
        }
        return why is null;
    }

    /// <summary>
    /// The binding as the file writes it.
    /// </summary>
    public XElement ToXml()
    {
        if (unknown is not null) return new XElement(unknown);
        if (Kind == "Mouse") return new XElement("Mouse", new XAttribute("button", Code));
        var e = new XElement(Kind, new XAttribute("code", Code));
        if (!Physical) e.SetAttributeValue("physical", "false");
        foreach (var (name, on) in new[] { ("shift", Shift), ("ctrl", Ctrl), ("alt", Alt), ("meta", Meta) })
            if (on) e.SetAttributeValue(name, "true");
        return e;
    }

    /// <summary>
    /// The binding as a Godot input event for <c>InputMap</c>; null for a kind this version does not know.
    /// </summary>
    public InputEvent? ToEvent()
    {
        if (Kind == "Mouse" && TryEnum<MouseButton>(Code, out var b)) return new InputEventMouseButton { ButtonIndex = b };
        if (Kind != "Key" || !TryEnum<Key>(Code, out var k)) return null;
        var e = new InputEventKey { ShiftPressed = Shift, CtrlPressed = Ctrl, AltPressed = Alt, MetaPressed = Meta };
        if (Physical) e.PhysicalKeycode = k;
        else e.Keycode = k;
        return e;
    }

    /// <summary>
    /// The binding as the player reads it: the modifiers, then the key's or button's name (<c>Ctrl+Shift+Space</c>); the
    /// Options' key page and the in-game tooltips name keys so.
    /// </summary>
    public string Text => (Ctrl ? "Ctrl+" : "") + (Alt ? "Alt+" : "") + (Shift ? "Shift+" : "") + (Meta ? "Meta+" : "") + Code;

    /// <summary>
    /// A Godot input event as a binding; null for an event that is no key or mouse button.
    /// </summary>
    public static InputBinding? From(InputEvent e) => e switch
    {
        InputEventKey k => new InputBinding
        {
            Kind = "Key", Physical = k.PhysicalKeycode != Key.None,
            Code = (k.PhysicalKeycode != Key.None ? k.PhysicalKeycode : k.Keycode).ToString(),
            Shift = k.ShiftPressed, Ctrl = k.CtrlPressed, Alt = k.AltPressed, Meta = k.MetaPressed,
        },
        InputEventMouseButton m => OfMouse(m.ButtonIndex),
        _ => null,
    };

    // by name only, as the file writes them
    static bool TryEnum<T>(string text, out T value) where T : struct, Enum =>
        Enum.TryParse(text, ignoreCase: true, out value) && text.Length > 0 && !char.IsDigit(text[0]) && text[0] != '-'
        && Enum.IsDefined(value);
}

/// <summary>
/// The player's key and mouse bindings (<c>settings.xml &lt;Input&gt;</c>), one <c>&lt;Action name&gt;</c> per input action
/// with its bindings:
/// <code><![CDATA[
/// <Input>
///   <Action name="engine.camera.forward"><Key code="W"/><Key code="Up"/></Action>
///   <Action name="engine.camera.zoom_in"><Mouse button="WheelUp"/><Key code="Plus"/><Key code="KpAdd"/></Action>
/// </Input>
/// ]]></code>
/// The file keeps the actions the player bound (<see cref="IsBound"/>: rebound, or read from the file, which before 0.4 wrote
/// every action) and no other, so a default binding a later version changes reaches an action the player never rebound; an
/// action put back to its defaults (<see cref="InputActions.ResetToDefault"/>) leaves the file, an action of a mod that is not
/// loaded keeps its line. A binding the file has wrong is reported and left out. Godot does not keep changes to its
/// <c>InputMap</c> made at run time; this section does.
/// </summary>
[SettingsSection("Input", "!engine.input")]
public sealed class InputSettings : SettingsSection
{
    readonly Dictionary<string, List<InputBinding>> bindings = new(StringComparer.Ordinal);
    // the file's order, then actions added later
    readonly List<string> order = new();
    // the actions the player bound (IsBound): the file keeps them
    readonly HashSet<string> bound = new(StringComparer.Ordinal);

    /// <summary>
    /// The game's bindings (bound to the game folder's <c>settings.xml</c> at the start).
    /// </summary>
    public static InputSettings Current { get; } = new();

    /// <summary>
    /// The actions that have bindings here, in the file's order.
    /// </summary>
    public IReadOnlyList<string> Actions => order;

    /// <summary>
    /// An action's bindings, or null when the file has none for it.
    /// </summary>
    public IReadOnlyList<InputBinding>? Of(string action) => bindings.TryGetValue(action, out var b) ? b : null;

    /// <summary>
    /// Sets an action's bindings as the player's (the caller announces the change with
    /// <see cref="SettingsSection.NotifyChanged"/>): the file keeps them.
    /// </summary>
    public void Set(string action, IEnumerable<InputBinding> list)
    {
        Put(action, list);
        bound.Add(action);
    }

    /// <summary>
    /// Sets an action's bindings as its defaults (its declaration's, <see cref="InputActions"/>): the file keeps none for it, so
    /// a later version's other defaults reach it.
    /// </summary>
    public void SetDefault(string action, IEnumerable<InputBinding> list)
    {
        Put(action, list);
        bound.Remove(action);
    }

    /// <summary>
    /// Whether the player bound the action (the file keeps its bindings); false for one at its declaration's defaults.
    /// </summary>
    public bool IsBound(string action) => bound.Contains(action);

    void Put(string action, IEnumerable<InputBinding> list)
    {
        if (!bindings.ContainsKey(action)) order.Add(action);
        bindings[action] = list.ToList();
    }

    protected override void ReadElement(XElement? element, ICollection<string> problems)
    {
        if (element is null) return;
        foreach (var a in element.Elements("Action"))
        {
            if ((string?)a.Attribute("name") is not { Length: > 0 } name)
            {
                problems.Add("<Input><Action> without a name: left out");
                continue;
            }
            var list = new List<InputBinding>();
            foreach (var e in a.Elements())
            {
                if (InputBinding.TryRead(e, out var b, out var why)) list.Add(b);
                else problems.Add($"<Input><Action name=\"{name}\">: {why}; left out");
            }
            Set(name, list);
        }
    }

    protected override void WriteElement(XElement element)
    {
        foreach (var name in order)
        {
            var a = element.Elements("Action").FirstOrDefault(x => (string?)x.Attribute("name") == name);
            if (!bound.Contains(name))
            {
                a?.Remove();
                continue;
            }
            if (a is null) element.Add(a = new XElement("Action", new XAttribute("name", name)));
            a.RemoveNodes();
            foreach (var b in bindings[name]) a.Add(b.ToXml());
        }
    }
}

/// <summary>
/// The game's input actions (Godot's <c>InputMap</c>) with the player's bindings: an action is declared once with its
/// default events, and the player's bindings from <see cref="InputSettings.Current"/> take their place where the file
/// has them. A rebinding goes into the map at once and into <c>settings.xml</c> shortly after. An input handler tests an
/// action by its <see cref="Name"/>, the name Godot takes, kept here once made:
/// <code><![CDATA[
/// InputActions.Declare("mymod.toggle_grid", new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.G } });
/// InputActions.Rebind("mymod.toggle_grid", new InputEvent[] { new InputEventKey { PhysicalKeycode = Key.H } });
///
/// public override void _UnhandledInput(InputEvent e)
/// {
///     if (e.IsActionPressed(InputActions.Name("mymod.toggle_grid"))) ToggleGrid();
/// }
/// ]]></code>
/// </summary>
public static class InputActions
{
    static readonly Dictionary<string, InputEvent[]> defaults = new(StringComparer.Ordinal);
    // the actions' names as Godot's StringName (Name), made once per name on the main thread
    static readonly Dictionary<string, StringName> names = new(StringComparer.Ordinal);

    /// <summary>
    /// An action's name as Godot's <c>StringName</c>, which <c>InputEvent.IsActionPressed</c>, <c>Input.IsActionPressed</c> and
    /// the others take: made at the action's first use and kept, the same object for every later call, for the game's actions,
    /// a mod's and Godot's own (<c>ui_cancel</c>). A string passed where Godot takes a <c>StringName</c> makes a new one per
    /// call (a tracked object with a finalizer, the analyzer's <c>SADK1004</c> in a hot path); this asks a dictionary by the
    /// string and makes nothing. A removed action keeps its name, which a later declaration reuses. Main thread only, as
    /// Godot's input is.
    /// </summary>
    [ModApi(Since = "0.4")]
    public static StringName Name(string action)
    {
        if (!names.TryGetValue(action, out var name)) names[action] = name = new StringName(action);
        return name;
    }

    /// <summary>
    /// Declares an action unless it exists: the player's bindings when the settings have them, else <c>defaults</c>, which
    /// the settings hold as the action's defaults (<see cref="InputSettings.SetDefault"/>: the file keeps none for it). False when
    /// the action existed.
    /// </summary>
    [ModApi]
    public static bool Declare(string action, IEnumerable<InputEvent> defaultEvents)
    {
        if (InputMap.HasAction(action)) return false;
        var fallback = defaultEvents.ToArray();
        defaults[action] = fallback;
        InputMap.AddAction(action);
        var own = InputSettings.Current.Of(action);
        var events = own is null ? fallback : own.Select(b => b.ToEvent()).OfType<InputEvent>().ToArray();
        foreach (var e in events) InputMap.ActionAddEvent(action, e);
        if (own is null) InputSettings.Current.SetDefault(action, Bindings(events));
        return true;
    }

    /// <summary>
    /// Binds an action to other events, in the map at once and in the settings.
    /// </summary>
    public static void Rebind(string action, IEnumerable<InputEvent> events)
    {
        var list = events.ToArray();
        Map(action, list);
        InputSettings.Current.Set(action, Bindings(list));
        InputSettings.Current.NotifyChanged();
    }

    static void Map(string action, InputEvent[] events)
    {
        if (!InputMap.HasAction(action)) InputMap.AddAction(action);
        InputMap.ActionEraseEvents(action);
        foreach (var e in events) InputMap.ActionAddEvent(action, e);
    }

    /// <summary>
    /// Puts an action back to the events it was declared with: the file keeps no bindings for it again.
    /// </summary>
    public static void ResetToDefault(string action)
    {
        if (!defaults.TryGetValue(action, out var events)) return;
        Map(action, events);
        InputSettings.Current.SetDefault(action, Bindings(events));
        InputSettings.Current.NotifyChanged();
    }

    /// <summary>
    /// Takes an action out of the map (its bindings stay in the settings).
    /// </summary>
    [ModApi]
    public static void Remove(string action)
    {
        if (InputMap.HasAction(action)) InputMap.EraseAction(action);
        defaults.Remove(action);
    }

    static IEnumerable<InputBinding> Bindings(IEnumerable<InputEvent> events) =>
        events.Select(InputBinding.From).OfType<InputBinding>();
}
