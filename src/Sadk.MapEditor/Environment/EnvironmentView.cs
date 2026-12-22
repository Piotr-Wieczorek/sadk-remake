using System.Runtime.CompilerServices;
using Core.Game.Rendering;
using Core.Game.Rendering.Terrain;
using Godot;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The environment of an open editor on the screen (docs/remake/map-editor.md §3.3): the session's
/// <see cref="EnvironmentState"/> shown in the map view at once (the shown map's environment replaced, the environment layer
/// told), the zone chosen in the Environment dialog and the Zones mode, the probe (the environment blended at the cursor), and
/// the map's water preset (Edit, Water shader) followed into the water and the terrain after every edit, undo and redo.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EnvironmentView
{
    static readonly ConditionalWeakTable<EditorContext, EnvironmentView> views = new();

    readonly EditorContext c;
    readonly bool shownAtFirst;
    int selected = -1, selectedHour = -1;
    double previewMinute;
    bool probe;
    SceneTree? tree;

    EnvironmentView(EditorContext c)
    {
        this.c = c;
        var defaults = c.Render.GameSettings().DefaultEnvironment;
        var shown = c.Shown.Environment;
        // the map's own file was read into an environment of its own; the game's default is shared and never changed in place
        bool own = shown is not null && !ReferenceEquals(shown, defaults);
        shownAtFirst = shown is not null;
        State = c.Session.StartEnvironment(shown ?? defaults ?? new EnvData(), own);
        State.Changed += Show;
        c.Session.History.Changed += FollowWater;
        tree = c.Marks.IsInsideTree() ? c.Marks.GetTree() : null;
        if (tree is not null) tree.ProcessFrame += Frame;
        // the maker sees what the map makes: its day and weather whatever the options say
        if (Served is { } layer) layer.ShowAll = true;
        Show();
        FollowWater();
    }

    /// <summary>
    /// The environment view of an open editor (made when the editor opens).
    /// </summary>
    public static EnvironmentView Of(EditorContext c) => views.GetValue(c, k => new EnvironmentView(k));

    internal static void Close(EditorContext c)
    {
        if (views.TryGetValue(c, out var v)) v.Detach();
        views.Remove(c);
    }

    public EditorContext Context => c;

    /// <summary>
    /// The map's environment as it is edited.
    /// </summary>
    public EnvironmentState State { get; }

    /// <summary>
    /// The chosen zone's index, or −1 for the map's own values.
    /// </summary>
    public int Selected
    {
        get => selected;
        set
        {
            value = value < 0 || value >= State.Env.Spheres.Count ? -1 : value;
            if (value == selected) return;
            selected = value;
            if (value >= 0 && selectedHour >= 0)
            {
                selectedHour = -1;
                ShowPreview();
            }
            SelectedChanged?.Invoke();
        }
    }

    /// <summary>
    /// The chosen zone or hour changed.
    /// </summary>
    public event Action? SelectedChanged;

    /// <summary>
    /// The chosen hour of the map's day (its index in <see cref="EnvDay.Hours"/>), or −1; choosing one leaves the zones' choice and
    /// shows the map at that hour.
    /// </summary>
    public int SelectedHour
    {
        get => selectedHour;
        set
        {
            int count = State.Env.Extras.Day?.Hours.Count ?? 0;
            value = value < 0 || value >= count ? -1 : value;
            if (value == selectedHour) return;
            selectedHour = value;
            if (value >= 0) selected = -1;
            ShowPreview();
            SelectedChanged?.Invoke();
        }
    }

    /// <summary>
    /// The minute of a match the map view shows (map-editor.md §3.3, the preview of the day and the weather; 0 at first): the hour
    /// the day has then, and the spells' weather then, drawn as an offline match on this map draws it.
    /// </summary>
    public double PreviewMinute
    {
        get => previewMinute;
        set
        {
            previewMinute = Math.Max(0, value);
            ShowPreview();
            PreviewChanged?.Invoke();
        }
    }

    /// <summary>
    /// The preview's minute changed.
    /// </summary>
    public event Action? PreviewChanged;

    /// <summary>
    /// The environment of the map view (its renderer's <see cref="IMapEnvironment"/>, core.game's environment layer or a mod's), or
    /// null while it shows no map.
    /// </summary>
    public IMapEnvironment? Environment => Served;

    void ShowPreview()
    {
        if (Served is not { } l) return;
        l.Preview = previewMinute * 60;
        var hours = State.Env.Extras.Day?.Hours;
        l.HourShown = selectedHour >= 0 && hours is not null && selectedHour < hours.Count ? hours[selectedHour].Hour : null;
    }

    /// <summary>
    /// The probe (map-editor.md §3.3): the map view is lit by the environment at the cursor instead of the camera's focus.
    /// </summary>
    public bool Probe
    {
        get => probe;
        set
        {
            probe = value;
            if (!value && Served is { } l) l.Probe = null;
        }
    }

    IMapEnvironment? Served => GodotObject.IsInstanceValid(c.Renderer) ? c.Renderer.Services.Get<IMapEnvironment>() : null;

    // the state into the shown map (a map that had no environment at all is shown unlit until it gets one of its own)
    void Show()
    {
        if (Selected >= State.Env.Spheres.Count) Selected = -1;
        if (selectedHour >= (State.Env.Extras.Day?.Hours.Count ?? 0)) SelectedHour = -1;
        ShowPreview();
        var env = !shownAtFirst && !State.Own ? null : State.Env;
        if (env is null && c.Shown.Environment is null) return;
        c.Shown.Environment = env;
        Served?.Refresh();
    }

    void Frame()
    {
        if (!probe || Served is not { } layer) return;
        layer.Probe = c.Hover is { } h ? ZoneSpace.FromGodot(h.Position) : null;
    }

    /// <summary>
    /// The water look the map names (MapInfo <c>+0x1cc</c>; out of range preset 0, <c>WorldRenderer::SetWaterPreset</c>
    /// S 006a66e0), shown when it is not the one the water is drawn with.
    /// </summary>
    void FollowWater()
    {
        var presets = c.Shown.Settings.WaterPresets;
        if (presets.Count == 0) return;
        int index = c.Edit.WaterPreset;
        var preset = presets[index >= 0 && index < presets.Count ? index : 0];
        if (ReferenceEquals(preset, c.Shown.Water) || !GodotObject.IsInstanceValid(c.Renderer)) return;
        c.Shown.Water = preset;
        c.Renderer.Layer<WaterLayer>()?.SetPreset(c.Shown);
        c.Renderer.Layer<TerrainLayer>()?.SetWater(preset);
    }

    void Detach()
    {
        State.Changed -= Show;
        c.Session.History.Changed -= FollowWater;
        if (tree is not null && GodotObject.IsInstanceValid(tree)) tree.ProcessFrame -= Frame;
        tree = null;
        if (Served is { } l)
        {
            l.Probe = null;
            l.ShowAll = false;
            l.HourShown = null;
            l.Preview = 0;
        }
    }
}
