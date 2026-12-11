using System.Globalization;
using System.Xml.Linq;
using Core.Game.Rendering;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Modes;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// Edit, Environment (<c>core.mapeditor.environment</c>, docs/remake/map-editor.md §3.3): the map's environment
/// (<c>world/environment.xml</c>, the original's <c>.bin</c> fields, <c>MapEnvData::LoadBin</c> S 006aea80) and its zones, every
/// change shown in the map view at once and kept as a step of the history (<see cref="EnvironmentState"/>); no Apply.
/// <list type="bullet">
/// <item><b>Map</b>: the sky dome (one of <c>graphics.xml</c>'s, <c>CEnviromentMgr::RenderSkydome</c> S 00683e50), the light's
/// heading and elevation (also by dragging the sun's arrow in the Zones mode; <c>MapEnvData::ApplyToDevice</c> S 006ae3a0),
/// the background (also the fog's colour), ambient and sunlight colours, the shadow intensity, the fog's start and end.</item>
/// <item><b>Zones</b> (the original's spheres, <c>MapEnvData::Update</c> S 006ae700): listed, added, removed, their centre and
/// radii typed (or dragged in the Zones mode, which the dialog chooses while it is open), their values edited as the map's.
/// The remake's own, greyed "Remake format only" in the Original format: a zone names only the values it is ticked for (a
/// partial zone) and blends linearly or along a smooth curve.</item>
/// <item><b>Probe</b>: the map view lit by the environment at the cursor instead of the camera's focus.</item>
/// <item><b>Presets</b> of kind <c>environment</c>: the map's own values (not its zones); and the game's default
/// (<c>local_enviroment.xml</c>, <c>MapEnvData::LoadDefaultsXml</c> S 006aec60) taken over by a button.</item>
/// </list>
/// The original's editor has no page for the environment (map-editor-devtools.md); the dialog is the remake's own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class EnvironmentDialog(EditorContext c) : EditDialog(c, "!core.mapeditor.environment.title")
{
    public const string DialogId = "core.mapeditor.environment";

    const string PresetKindName = "environment";

    EnvironmentView? view;
    string? previousMode;
    ItemList? list;
    Button? removeZone;
    CheckButton? onMap;
    GridContainer? mapRows, zoneRows, valueRows;
    OptionButton? skydome, blend;
    SpinBox? heading, elevation, centreX, centreZ, inner, outer, shadow, fogStart, fogEnd;
    ColorPickerButton? background, ambient, light;
    readonly Dictionary<EnvFields, CheckBox> names = new();
    Label? remakeNote;
    bool filling;

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override bool HasApply => false;
    protected override string? PresetKind => PresetKindName;
    protected override Vector2I Size => new(560, 760);

    EnvironmentState State => view!.State;

    protected override string? Apply(EditScope where) => null;

    protected override Control BuildContent()
    {
        view = EnvironmentView.Of(Context);
        var box = new VBoxContainer();

        // the targets: the map and its zones
        list = new ItemList { CustomMinimumSize = new Vector2(0, 110), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SelectMode = ItemList.SelectModeEnum.Single };
        list.ItemSelected += i => { if (!filling) view.Selected = (int)i - 1; };
        box.AddChild(list);
        var buttons = new HBoxContainer();
        var add = Button("!core.mapeditor.environment.addzone");
        add.Pressed += AddZoneAtCentre;
        buttons.AddChild(add);
        removeZone = Button("!core.mapeditor.environment.removezone");
        removeZone.Pressed += RemoveZone;
        buttons.AddChild(removeZone);
        onMap = new CheckButton { Text = Locale.Fetch("!core.mapeditor.environment.onmap"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        onMap.Toggled += on => { if (!filling) ZonesOnMap(on); };
        buttons.AddChild(onMap);
        box.AddChild(buttons);
        var probe = new CheckBox { Text = Locale.Fetch("!core.mapeditor.environment.probe"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            TooltipText = Locale.Fetch("!core.mapeditor.environment.probe.tip") };
        probe.Toggled += on => view.Probe = on;
        box.AddChild(probe);
        box.AddChild(new HSeparator());

        // the map's own: sky dome and light
        skydome = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        foreach (var (name, _, _) in Context.Shown.Settings.Skydomes) skydome.AddItem(name);
        skydome.ItemSelected += i => Edit("skydome", e => e.Skydome = (int)i, map: true);
        heading = Spin(-360, 360, 1, v => Edit("heading", e => e.Heading = (int)v, map: true));
        elevation = Spin(-90, 90, 1, v => Edit("elevation", e => e.Elevation = (int)v, map: true));
        mapRows = DialogRows.Grid(("!core.mapeditor.environment.skydome", skydome), ("!core.mapeditor.environment.heading", heading),
            ("!core.mapeditor.environment.elevation", elevation));
        box.AddChild(mapRows);

        // a zone's place, size and blend
        centreX = Spin(-100000, 100000, 1, v => EditZone("x", z => z.CentreX = (float)v));
        centreZ = Spin(-100000, 100000, 1, v => EditZone("z", z => z.CentreZ = (float)v));
        inner = Spin(0, 100000, 1, v => EditZone("inner", z => { z.Inner = (float)v; z.Outer = Math.Max(z.Outer, z.Inner); }));
        outer = Spin(0, 100000, 1, v => EditZone("outer", z => { z.Outer = (float)v; z.Inner = Math.Min(z.Inner, z.Outer); }));
        blend = DialogRows.Choice(["!core.mapeditor.environment.blend.linear", "!core.mapeditor.environment.blend.smooth"], 0,
            i => EditZone("blend", z => z.Blend = i == 1 ? EnvBlend.Smooth : EnvBlend.Linear, merge: false));
        zoneRows = DialogRows.Grid(("!core.mapeditor.environment.centrex", centreX), ("!core.mapeditor.environment.centrez", centreZ),
            ("!core.mapeditor.environment.inner", inner), ("!core.mapeditor.environment.outer", outer),
            ("!core.mapeditor.environment.blend", blend));
        box.AddChild(zoneRows);
        remakeNote = new Label { Text = Locale.Fetch("!core.mapeditor.environment.remakeonly"), AutowrapMode = TextServer.AutowrapMode.WordSmart,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, Modulate = new Color(1, 1, 1, 0.7f) };
        box.AddChild(remakeNote);
        box.AddChild(new HSeparator());

        // the values: the map's, or the chosen zone's with what it names
        background = Colour(c => EditValues("background", e => e.Background = Rgb(c)));
        ambient = Colour(c => EditValues("ambient", e => e.Ambient = Rgb(c)));
        light = Colour(c => EditValues("light", e => e.LightColor = Rgb(c)));
        shadow = Spin(0, 1, 0.01, v => EditValues("shadow", e => e.ShadowIntensity = (float)v));
        shadow.AllowGreater = true;
        fogStart = Spin(0, 100000, 1, v => EditValues("fogstart", e => e.Fog = [(float)v, At(e.Fog, 1)]));
        fogEnd = Spin(0, 100000, 1, v => EditValues("fogend", e => e.Fog = [At(e.Fog, 0), (float)v]));
        valueRows = new GridContainer { Columns = 3 };
        ValueRow(EnvFields.Background, "!core.mapeditor.environment.background", background);
        ValueRow(EnvFields.Ambient, "!core.mapeditor.environment.ambient", ambient);
        ValueRow(EnvFields.LightColor, "!core.mapeditor.environment.light", light);
        ValueRow(EnvFields.Shadow, "!core.mapeditor.environment.shadow", shadow);
        ValueRow(EnvFields.Fog, "!core.mapeditor.environment.fogstart", fogStart);
        ValueRow(EnvFields.None, "!core.mapeditor.environment.fogend", fogEnd);
        box.AddChild(valueRows);
        var reset = Button("!core.mapeditor.environment.default");
        reset.TooltipText = Locale.Fetch("!core.mapeditor.environment.default.tip");
        reset.Pressed += TakeDefault;
        box.AddChild(reset);

        State.Changed += Fill;
        view.SelectedChanged += Fill;
        Context.Session.FormatChanged += Fill;
        Context.ModeChanged += Fill;
        previousMode = Context.ModeId;
        ZonesOnMap(true);
        Fill();
        return box;
    }

    protected override void OnClosing()
    {
        if (view is null) return;
        State.Changed -= Fill;
        view.SelectedChanged -= Fill;
        Context.Session.FormatChanged -= Fill;
        Context.ModeChanged -= Fill;
        view.Probe = false;
        if (Context.ModeId == ZonesMode.Id) Context.SetMode(previousMode is { } m && m != ZonesMode.Id ? m : HeightsMode.Id);
    }

    void ZonesOnMap(bool on)
    {
        if (on)
        {
            if (Context.ModeId != ZonesMode.Id) previousMode = Context.ModeId;
            Context.SetMode(ZonesMode.Id);
        }
        else if (Context.ModeId == ZonesMode.Id) Context.SetMode(previousMode is { } m && m != ZonesMode.Id ? m : HeightsMode.Id);
    }

    // ── The controls ─────────────────────────────────────────────────────────────────────────────────────────────────

    static Button Button(string text) => new() { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };

    SpinBox Spin(double min, double max, double step, Action<double> set)
    {
        var box = new SpinBox { MinValue = min, MaxValue = max, Step = step, AllowGreater = false, AllowLesser = false };
        box.ValueChanged += v => { if (!filling) set(v); };
        return box;
    }

    ColorPickerButton Colour(Action<Color> set)
    {
        var button = new ColorPickerButton { EditAlpha = false, CustomMinimumSize = new Vector2(80, 24) };
        button.ColorChanged += c => { if (!filling) set(c); };
        return button;
    }

    void ValueRow(EnvFields field, string label, Control control)
    {
        valueRows!.AddChild(new Label { Text = Locale.Fetch(label), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        valueRows.AddChild(control);
        if (field == EnvFields.None)
        {
            valueRows.AddChild(new Control());
            return;
        }
        var named = new CheckBox { Text = Locale.Fetch("!core.mapeditor.environment.names"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            TooltipText = Locale.Fetch("!core.mapeditor.environment.names.tip") };
        named.Toggled += on => { if (!filling) EditZone("names", z => z.Env.Sets = on ? z.Env.Sets | field : z.Env.Sets & ~field, merge: false); };
        names[field] = named;
        valueRows.AddChild(named);
    }

    static float[] Rgb(Color c) => [c.R, c.G, c.B];

    static Color ColourOf(float[] v) => new(At(v, 0), At(v, 1), At(v, 2));

    static float At(float[] v, int i) => i < v.Length ? v[i] : 0;

    // ── Changes ──────────────────────────────────────────────────────────────────────────────────────────────────────

    string Target => view!.Selected < 0 ? "map" : $"zone {view.Selected}";

    void Edit(string what, Action<EnvData> change, bool map)
    {
        if (filling) return;
        State.Change(StepName(what), change, map ? $"map {what}" : $"{Target} {what}");
    }

    // a value of the chosen target: the map's, or the zone's (which then names it)
    void EditValues(string what, Action<EnvData> change)
    {
        if (filling) return;
        int k = view!.Selected;
        State.Change(StepName(what), e =>
        {
            if (k < 0 || k >= e.Spheres.Count) change(e);
            else
            {
                var z = e.Spheres[k].Env;
                change(z);
                z.Sets |= Field(what);
            }
        }, $"{Target} {what}");
    }

    void EditZone(string what, Action<EnvSphere> change, bool merge = true)
    {
        if (filling) return;
        int k = view!.Selected;
        if (k < 0) return;
        State.Change(StepName(what), e => { if (k < e.Spheres.Count) change(e.Spheres[k]); }, merge ? $"{Target} {what}" : null);
    }

    static EnvFields Field(string what) => what switch
    {
        "background" => EnvFields.Background,
        "ambient" => EnvFields.Ambient,
        "light" => EnvFields.LightColor,
        "shadow" => EnvFields.Shadow,
        _ => EnvFields.Fog,
    };

    static string StepName(string what) => $"!core.mapeditor.environment.step.{what}";

    void AddZoneAtCentre()
    {
        var (x, z) = ZoneSpace.FromGodot(Context.Camera.Focus);
        var (x0, x1, _, _) = Context.Geometry.Extent;
        float r = MathF.Round((x1 - x0) / 20);
        int index = State.Env.Spheres.Count;
        State.Change("!core.mapeditor.environment.step.addzone", e =>
        {
            var values = e.Clone();
            values.Spheres.Clear();
            values.Skydome = values.Heading = values.Elevation = 0;
            e.Spheres.Add(new EnvSphere(x, z, r, 2 * r, values));
        });
        view!.Selected = index;
    }

    void RemoveZone()
    {
        int k = view!.Selected;
        if (k < 0) return;
        State.Change("!core.mapeditor.environment.step.removezone", e => { if (k < e.Spheres.Count) e.Spheres.RemoveAt(k); });
        view.Selected = -1;
    }

    // the game's default (local_enviroment.xml) in place of the map's own values; the zones stay
    void TakeDefault()
    {
        if (Context.Render.GameSettings().DefaultEnvironment is not { } d)
        {
            Say("!core.mapeditor.environment.nodefault");
            return;
        }
        State.Change("!core.mapeditor.environment.step.default", e => TakeValues(e, d, sky: true));
        Say("!core.mapeditor.environment.defaulttaken");
    }

    static void TakeValues(EnvData into, EnvData from, bool sky)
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

    // ── Presets: the map's own values ────────────────────────────────────────────────────────────────────────────────

    protected override XElement? SavePreset()
    {
        var e = State.Env.Clone();
        e.Spheres.Clear();
        return e.ToXml();
    }

    protected override void LoadPreset(XElement body)
    {
        var p = EnvData.FromXml(body);
        State.Change("!core.mapeditor.environment.step.preset", e => TakeValues(e, p, sky: true));
    }

    // ── Showing the state ────────────────────────────────────────────────────────────────────────────────────────────

    void Fill()
    {
        if (view is null || list is null) return;
        filling = true;
        try
        {
            var env = State.Env;
            int k = view.Selected;
            list.Clear();
            list.AddItem(Locale.Fetch("!core.mapeditor.environment.map"));
            for (int i = 0; i < env.Spheres.Count; i++)
            {
                var z = env.Spheres[i];
                list.AddItem(string.Format(CultureInfo.InvariantCulture, Locale.Fetch("!core.mapeditor.environment.zone"), i + 1,
                    z.CentreX, z.CentreZ, z.Inner, z.Outer) + (z.Env.Sets != EnvFields.All ? " *" : ""));
            }
            list.Select(k + 1);
            removeZone!.Disabled = k < 0;
            onMap!.ButtonPressed = Context.ModeId == ZonesMode.Id;
            mapRows!.Visible = k < 0;
            zoneRows!.Visible = k >= 0;
            bool original = Context.Session.Format == MapFormat.Original;
            remakeNote!.Visible = k >= 0 && original;
            skydome!.Select(env.Skydome >= 0 && env.Skydome < skydome.ItemCount ? env.Skydome : -1);
            heading!.Value = env.Heading;
            elevation!.Value = env.Elevation;
            var values = env;
            if (k >= 0)
            {
                var z = env.Spheres[k];
                values = z.Env;
                centreX!.Value = z.CentreX;
                centreZ!.Value = z.CentreZ;
                inner!.Value = z.Inner;
                outer!.Value = z.Outer;
                blend!.Select(z.Blend == EnvBlend.Smooth ? 1 : 0);
                // the remake's own: greyed in the Original format (a smooth zone stays as it is until it is set back)
                blend.Disabled = original && z.Blend == EnvBlend.Linear;
                blend.TooltipText = original ? Locale.Fetch("!core.mapeditor.remakeonly") : "";
            }
            // a value a zone does not name shows the map's
            EnvData Shown(EnvFields f) => (values.Sets & f) != 0 ? values : env;
            background!.Color = ColourOf(Shown(EnvFields.Background).Background);
            ambient!.Color = ColourOf(Shown(EnvFields.Ambient).Ambient);
            light!.Color = ColourOf(Shown(EnvFields.LightColor).LightColor);
            shadow!.Value = Shown(EnvFields.Shadow).ShadowIntensity;
            fogStart!.Value = At(Shown(EnvFields.Fog).Fog, 0);
            fogEnd!.Value = At(Shown(EnvFields.Fog).Fog, 1);
            foreach (var (field, box) in names)
            {
                // shown for a zone only (kept in the grid for the map, so the columns stay)
                box.Modulate = k >= 0 ? Colors.White : Colors.Transparent;
                box.MouseFilter = k >= 0 ? Control.MouseFilterEnum.Stop : Control.MouseFilterEnum.Ignore;
                box.ButtonPressed = (values.Sets & field) != 0;
                // a partial zone is the remake's own: in the Original format a zone names every value (ticking one back is allowed)
                box.Disabled = k < 0 || (original && box.ButtonPressed);
                box.TooltipText = Locale.Fetch(original ? "!core.mapeditor.remakeonly" : "!core.mapeditor.environment.names.tip");
            }
        }
        finally { filling = false; }
    }
}
