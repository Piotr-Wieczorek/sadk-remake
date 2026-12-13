using System.Globalization;
using Core.Game.Rendering;
using Core.MapEditor.Dialogs;
using Core.Game.Rendering.Weather;
using Godot;
using Sadk.Engine.Text;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The environment dialog's remake additions (docs/remake/map-editor.md §3.3 "Beyond the base game"; the remake's own, the original
/// has no weather and no running day): three tabs beside the Light tab and the preview row under them.
/// <list type="bullet">
/// <item><b>Water and sky</b>, for the map or the chosen zone, each value named by its box (a zone's unnamed value is the map's, the
/// map's unnamed water is its water look's own colour): the water's colour and how strongly it covers the look's, the sky's colour
/// overhead, the exposure, the sun's disc.</item>
/// <item><b>Weather</b>: the standing weather of the map or the chosen zone (a kind of the weather table, its strength, the wind's
/// heading and speed); for the map its spells (from which minute, how long, which weather) and its random spells (how often, how
/// long, which kinds, how strong, how much wind).</item>
/// <item><b>Day</b>, the map's: the day's length in minutes of the match's clock and the hour it starts at, or a fixed hour; Add
/// hour puts the light the map has at the shown hour into an hour of its own, chosen in the list and edited on the Light tab.</item>
/// <item><b>Preview</b>: the minute of a match the map view shows (its hour, its spells' weather), as an offline match on this map
/// draws it.</item>
/// </list>
/// Every change is a step of the history (<see cref="EnvironmentState"/>). In the Original format all of it is greyed "Remake format
/// only"; a named value can still be taken away.
/// </summary>
public sealed partial class EnvironmentDialog
{
    TabContainer? tabs;
    readonly List<Control> remakeOnly = new();
    readonly List<Label> remakeNotes = new();
    // water and sky
    CheckBox? waterNamed, zenithNamed, exposureNamed, sunNamed;
    ColorPickerButton? waterColour, zenithColour;
    SpinBox? waterStrength, exposureValue, sunValue;
    // weather
    CheckBox? weatherNamed;
    OptionButton? weatherKind;
    SpinBox? weatherStrength, windHeading, windSpeed;
    Control? mapWeather;
    ItemList? spellList;
    int spell = -1;
    Button? removeSpell;
    GridContainer? spellRows;
    OptionButton? spellKind;
    SpinBox? spellFrom, spellLength, spellStrength, spellWind, spellWindSpeed;
    CheckBox? randomOn;
    SpinBox? randomEvery, randomLength, randomMin, randomMax, randomWind;
    readonly Dictionary<string, CheckBox> randomKinds = new(StringComparer.Ordinal);
    IReadOnlyList<WeatherKind> kindList = [];
    // day
    CheckBox? dayOn, fixedOn;
    SpinBox? dayLength, dayStart, fixedHour;
    Button? addHour, removeHour;
    Control? dayRows;
    // preview
    SpinBox? previewMinute;
    Label? previewSays;

    void BuildExtras(TabContainer into)
    {
        kindList = Kinds();
        into.AddChild(WaterAndSkyTab());
        into.AddChild(WeatherTab());
        into.AddChild(DayTab());
        view!.PreviewChanged += FillPreview;
    }

    IReadOnlyList<WeatherKind> Kinds()
    {
        if (GodotObject.IsInstanceValid(Context.Renderer) && Context.Renderer.Layer<WeatherLayer>() is { } layer) return layer.Kinds.All;
        return WeatherKinds.Read(Context.Render.Document(WeatherKinds.TablePath), []).All;
    }

    // ── Water and sky ────────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer WaterAndSkyTab()
    {
        var tab = Tab("!core.mapeditor.environment.tab.water");
        var grid = new GridContainer { Columns = 3 };
        waterColour = Colour(c => EditExtras("water", x => x.Water = (x.Water ?? DefaultWater()) with { Red = c.R, Green = c.G, Blue = c.B }));
        waterStrength = Spin(0, 1, 0.05, v => EditExtras("waterstrength", x => x.Water = (x.Water ?? DefaultWater()) with { Strength = (float)v }));
        waterNamed = Named(on => EditExtras("waternamed", x => x.Water = on ? DefaultWater() : null, merge: false));
        ExtraRow(grid, "!core.mapeditor.environment.water", waterColour, waterNamed);
        ExtraRow(grid, "!core.mapeditor.environment.waterstrength", waterStrength, null);
        zenithColour = Colour(c => EditExtras("zenith", x => x.Zenith = [c.R, c.G, c.B]));
        zenithNamed = Named(on => EditExtras("zenithnamed", x => x.Zenith = on ? DefaultZenith() : null, merge: false));
        ExtraRow(grid, "!core.mapeditor.environment.zenith", zenithColour, zenithNamed);
        exposureValue = Spin(0.25, 4, 0.05, v => EditExtras("exposure", x => x.Exposure = (float)v));
        exposureNamed = Named(on => EditExtras("exposurenamed", x => x.Exposure = on ? 1 : null, merge: false));
        ExtraRow(grid, "!core.mapeditor.environment.exposure", exposureValue, exposureNamed);
        sunValue = Spin(0, 30, 0.5, v => EditExtras("sun", x => x.Sun = (float)v));
        sunNamed = Named(on => EditExtras("sunnamed", x => x.Sun = on ? 4 : null, merge: false));
        ExtraRow(grid, "!core.mapeditor.environment.sun", sunValue, sunNamed);
        tab.AddChild(grid);
        tab.AddChild(Note("!core.mapeditor.environment.water.tip", always: true));
        tab.AddChild(Note("!core.mapeditor.remakeonly"));
        return tab;
    }

    // the water look's own colour at full strength: ticking the box changes nothing until the colour is changed
    EnvWater DefaultWater()
    {
        var presets = Context.Shown.Settings.WaterPresets;
        int i = Context.Edit.WaterPreset;
        var c = presets.Count > 0 ? presets[i >= 0 && i < presets.Count ? i : 0].WaterColor : null;
        return new EnvWater(At(c ?? [], 0), At(c ?? [], 1), At(c ?? [], 2), 1);
    }

    float[] DefaultZenith() => (float[])(ShownValues().Background).Clone();

    // ── Weather ──────────────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer WeatherTab()
    {
        var tab = Tab("!core.mapeditor.environment.tab.weather");
        weatherKind = KindChoice(i => EditWeather("weatherkind", w => w with { Kind = KindAt(i) }));
        weatherNamed = Named(on => EditExtras("weathernamed", x => x.Weather = on ? new EnvWeather(KindAt(0), 0.5f) : null, merge: false));
        weatherStrength = Spin(0, 1, 0.05, v => EditWeather("weatherstrength", w => w with { Strength = (float)v }));
        windHeading = Spin(-360, 360, 1, v => EditWeather("wind", w => w with { WindHeading = (float)v }));
        windSpeed = Spin(0, 50, 0.5, v => EditWeather("windspeed", w => w with { WindSpeed = (float)v }));
        var grid = new GridContainer { Columns = 3 };
        ExtraRow(grid, "!core.mapeditor.environment.weather", weatherKind, weatherNamed);
        ExtraRow(grid, "!core.mapeditor.environment.strength", weatherStrength, null);
        ExtraRow(grid, "!core.mapeditor.environment.wind", windHeading, null);
        ExtraRow(grid, "!core.mapeditor.environment.windspeed", windSpeed, null);
        tab.AddChild(grid);

        // the map's spells
        var spells = new VBoxContainer();
        spells.AddChild(new HSeparator());
        spells.AddChild(Label("!core.mapeditor.environment.spells"));
        spellList = new ItemList { CustomMinimumSize = new Vector2(0, 80), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SelectMode = ItemList.SelectModeEnum.Single };
        spellList.ItemSelected += i => { if (!filling) { spell = (int)i; Fill(); } };
        spells.AddChild(spellList);
        var buttons = new HBoxContainer();
        var add = Button("!core.mapeditor.environment.addspell");
        add.Pressed += AddSpell;
        buttons.AddChild(add);
        removeSpell = Button("!core.mapeditor.environment.removespell");
        removeSpell.Pressed += RemoveSpell;
        buttons.AddChild(removeSpell);
        remakeOnly.Add(add);
        spells.AddChild(buttons);
        spellKind = KindChoice(i => EditSpell("spellkind", s => s with { Weather = s.Weather with { Kind = KindAt(i) } }));
        spellFrom = Spin(0, 100000, 0.5, v => EditSpell("spellfrom", s => s with { From = (float)v }));
        spellLength = Spin(0, 100000, 0.5, v => EditSpell("spelllength", s => s with { Length = (float)v }));
        spellStrength = Spin(0, 1, 0.05, v => EditSpell("spellstrength", s => s with { Weather = s.Weather with { Strength = (float)v } }));
        spellWind = Spin(-360, 360, 1, v => EditSpell("spellwind", s => s with { Weather = s.Weather with { WindHeading = (float)v } }));
        spellWindSpeed = Spin(0, 50, 0.5, v => EditSpell("spellwindspeed", s => s with { Weather = s.Weather with { WindSpeed = (float)v } }));
        spellRows = DialogRows.Grid(("!core.mapeditor.environment.weather", spellKind), ("!core.mapeditor.environment.from", spellFrom),
            ("!core.mapeditor.environment.length", spellLength), ("!core.mapeditor.environment.strength", spellStrength),
            ("!core.mapeditor.environment.wind", spellWind), ("!core.mapeditor.environment.windspeed", spellWindSpeed));
        spells.AddChild(spellRows);

        // the random spells
        spells.AddChild(new HSeparator());
        randomOn = Check("!core.mapeditor.environment.random", on => EditRandom("randomon", r => on ? r ?? NewRandom() : null, merge: false));
        spells.AddChild(randomOn);
        randomEvery = Spin(0, 100000, 0.5, v => EditRandom("randomevery", r => Changed(r, x => x.Every = (float)v)));
        randomLength = Spin(0.1, 100000, 0.5, v => EditRandom("randomlength", r => Changed(r, x => x.Length = (float)v)));
        randomMin = Spin(0, 1, 0.05, v => EditRandom("randommin", r => Changed(r, x => { x.MinStrength = (float)v; x.MaxStrength = Math.Max(x.MaxStrength, x.MinStrength); })));
        randomMax = Spin(0, 1, 0.05, v => EditRandom("randommax", r => Changed(r, x => { x.MaxStrength = (float)v; x.MinStrength = Math.Min(x.MinStrength, x.MaxStrength); })));
        randomWind = Spin(0, 50, 0.5, v => EditRandom("randomwind", r => Changed(r, x => x.Wind = (float)v)));
        spells.AddChild(DialogRows.Grid(("!core.mapeditor.environment.every", randomEvery), ("!core.mapeditor.environment.length", randomLength),
            ("!core.mapeditor.environment.strengthfrom", randomMin), ("!core.mapeditor.environment.strengthto", randomMax),
            ("!core.mapeditor.environment.windspeed", randomWind)));
        var kinds = new HFlowContainer();
        foreach (var kind in kindList)
        {
            string id = kind.Id;
            var box = Check(kind.Name, on => EditRandom("randomkinds", r => Changed(r, x =>
            {
                x.Kinds.Remove(id);
                if (on) x.Kinds.Add(id);
            }), merge: false));
            randomKinds[id] = box;
            kinds.AddChild(box);
        }
        spells.AddChild(kinds);
        spells.AddChild(Note("!core.mapeditor.environment.spells.tip", always: true));
        mapWeather = spells;
        tab.AddChild(spells);
        tab.AddChild(Note("!core.mapeditor.remakeonly"));
        return tab;
    }

    EnvRandomSpells NewRandom()
    {
        var r = new EnvRandomSpells { Every = 20, Length = 4, MinStrength = 0.3f, MaxStrength = 1 };
        if (kindList.Count > 0) r.Kinds.Add(kindList[0].Id);
        return r;
    }

    static EnvRandomSpells? Changed(EnvRandomSpells? r, Action<EnvRandomSpells> change)
    {
        if (r is null) return null;
        var c = r.Clone();
        change(c);
        return c;
    }

    string KindAt(int i) => i >= 0 && i < kindList.Count ? kindList[i].Id : "";

    OptionButton KindChoice(Action<int> set)
    {
        var o = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
        foreach (var k in kindList) o.AddItem(k.Name.StartsWith('!') ? Locale.Fetch(k.Name) : k.Name);
        o.ItemSelected += i => { if (!filling) set((int)i); };
        remakeOnly.Add(o);
        return o;
    }

    void AddSpell()
    {
        float from = (float)Math.Round(view!.PreviewMinute, 1);
        int at = State.Env.Extras.Spells?.Fixed.Count ?? 0;
        if (State.Change("!core.mapeditor.environment.step.addspell", e =>
            {
                var s = e.Extras.Spells ??= new EnvSpells();
                s.Fixed.Add(new EnvSpell(from, 5, new EnvWeather(KindAt(0), 0.7f)));
            }))
        {
            spell = at;
            Fill();
        }
    }

    void RemoveSpell()
    {
        int k = spell;
        State.Change("!core.mapeditor.environment.step.removespell", e =>
        {
            if (e.Extras.Spells is not { } s || k < 0 || k >= s.Fixed.Count) return;
            s.Fixed.RemoveAt(k);
            if (s.IsEmpty) e.Extras.Spells = null;
        });
        spell = -1;
        Fill();
    }

    void EditSpell(string what, Func<EnvSpell, EnvSpell> change)
    {
        if (filling) return;
        int k = spell;
        State.Change(StepName(what), e =>
        {
            if (e.Extras.Spells is { } s && k >= 0 && k < s.Fixed.Count) s.Fixed[k] = change(s.Fixed[k]);
        }, $"spell {k} {what}");
    }

    void EditRandom(string what, Func<EnvRandomSpells?, EnvRandomSpells?> change, bool merge = true)
    {
        if (filling) return;
        State.Change(StepName(what), e =>
        {
            var s = e.Extras.Spells ?? new EnvSpells();
            s.Random = change(s.Random);
            e.Extras.Spells = s.IsEmpty ? null : s;
        }, merge ? $"random {what}" : null);
    }

    void EditWeather(string what, Func<EnvWeather, EnvWeather> change) =>
        EditExtras(what, x => { if (x.Weather is { } w) x.Weather = change(w); });

    // ── Day ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer DayTab()
    {
        var tab = Tab("!core.mapeditor.environment.tab.day");
        dayOn = Check("!core.mapeditor.environment.day", on => EditDay("dayon", d => on ? d ?? NewDay() : null, merge: false));
        tab.AddChild(dayOn);
        var rows = new VBoxContainer();
        dayLength = Spin(0, 100000, 1, v => EditDay("daylength", d => Changed(d, x => x.Length = (float)v)));
        dayStart = Spin(0, 24, 0.25, v => EditDay("daystart", d => Changed(d, x => x.Start = EnvDay.Wrap((float)v))));
        fixedHour = Spin(0, 24, 0.25, v => EditDay("dayfixed", d => Changed(d, x => x.Fixed = EnvDay.Wrap((float)v))));
        fixedOn = Check("!core.mapeditor.environment.fixed", on => EditDay("fixedon", d => Changed(d, x => x.Fixed = on ? x.Start : (float?)null), merge: false));
        rows.AddChild(DialogRows.Grid(("!core.mapeditor.environment.daylength", dayLength), ("!core.mapeditor.environment.daystart", dayStart)));
        var fixedRow = new HBoxContainer();
        fixedRow.AddChild(fixedOn);
        fixedRow.AddChild(fixedHour);
        rows.AddChild(fixedRow);
        var buttons = new HBoxContainer();
        addHour = Button("!core.mapeditor.environment.addhour");
        addHour.Pressed += AddHour;
        buttons.AddChild(addHour);
        removeHour = Button("!core.mapeditor.environment.removehour");
        removeHour.Pressed += RemoveHour;
        buttons.AddChild(removeHour);
        remakeOnly.Add(addHour);
        rows.AddChild(buttons);
        rows.AddChild(Note("!core.mapeditor.environment.day.tip", always: true));
        dayRows = rows;
        tab.AddChild(rows);
        tab.AddChild(Note("!core.mapeditor.remakeonly"));
        return tab;
    }

    EnvDay NewDay() => new() { Length = 24, Start = Context.Render.GameSettings().LocalTime };

    static EnvDay? Changed(EnvDay? d, Action<EnvDay> change)
    {
        if (d is null) return null;
        var c = d.Clone();
        change(c);
        return c;
    }

    void EditDay(string what, Func<EnvDay?, EnvDay?> change, bool merge = true)
    {
        if (filling) return;
        State.Change(StepName(what), e => e.Extras.Day = change(e.Extras.Day), merge ? $"day {what}" : null);
    }

    // an hour of its own at the hour shown, with the light the map has then
    void AddHour()
    {
        var layer = view!.EnvironmentLayer;
        float hour = (float)Math.Round(layer?.Hour ?? State.Env.Extras.Day?.Start ?? 12, 2);
        var env = State.Env;
        var values = DayTime.At(env, env.Extras.Day, hour).Env;
        var own = new EnvData
        {
            Skydome = values.Skydome, Heading = values.Heading, Elevation = values.Elevation,
            Background = (float[])values.Background.Clone(), Ambient = (float[])values.Ambient.Clone(),
            LightColor = (float[])values.LightColor.Clone(), ShadowIntensity = values.ShadowIntensity, Fog = (float[])values.Fog.Clone(),
        };
        int at = -1;
        if (!State.Change("!core.mapeditor.environment.step.addhour", e =>
            {
                var d = e.Extras.Day ??= NewDay();
                d.Hours.RemoveAll(h => MathF.Abs(h.Hour - hour) < 0.01f);
                d.Hours.Add(new EnvHour { Hour = hour, Values = own });
                d.Sort();
                at = d.Hours.FindIndex(h => h.Hour == hour);
            })) return;
        view.SelectedHour = at;
    }

    void RemoveHour()
    {
        int h = view!.SelectedHour;
        if (h < 0) return;
        State.Change("!core.mapeditor.environment.step.removehour", e => { if (e.Extras.Day is { } d && h < d.Hours.Count) d.Hours.RemoveAt(h); });
        view.SelectedHour = -1;
    }

    // ── Preview ──────────────────────────────────────────────────────────────────────────────────────────────────────

    HBoxContainer PreviewRow()
    {
        var row = new HBoxContainer();
        row.AddChild(Label("!core.mapeditor.environment.preview"));
        previewMinute = new SpinBox { MinValue = 0, MaxValue = 100000, Step = 0.5, Value = view!.PreviewMinute, TooltipText = Locale.Fetch("!core.mapeditor.environment.preview.tip") };
        previewMinute.ValueChanged += v => { if (!filling) view.PreviewMinute = v; };
        row.AddChild(previewMinute);
        previewSays = new Label { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true };
        row.AddChild(previewSays);
        return row;
    }

    void FillPreview()
    {
        if (previewSays is null || view is null) return;
        filling = true;
        try { previewMinute!.Value = view.PreviewMinute; }
        finally { filling = false; }
        var layer = view.EnvironmentLayer;
        var parts = new List<string>();
        if (State.Env.Extras.Day is not null)
        {
            float hour = view.SelectedHour >= 0 && State.Env.Extras.Day.Hours.Count > view.SelectedHour
                ? State.Env.Extras.Day.Hours[view.SelectedHour].Hour : DayTime.HourAt(State.Env.Extras.Day, view.PreviewMinute * 60);
            parts.Add(HourText(hour));
        }
        if (layer?.Plan?.SpellAt(view.PreviewMinute, out float fade) is { } w)
            parts.Add(string.Format(CultureInfo.InvariantCulture, Locale.Fetch("!core.mapeditor.environment.preview.spell"), KindName(w.Kind), w.Strength * fade));
        previewSays.Text = string.Join("  ", parts);
    }

    string KindName(string id) => kindList.FirstOrDefault(k => k.Id == id) is { } k ? (k.Name.StartsWith('!') ? Locale.Fetch(k.Name) : k.Name) : id;

    // ── Editing the chosen target's additions ────────────────────────────────────────────────────────────────────────

    // the map's additions, or the chosen zone's (an hour has none)
    void EditExtras(string what, Action<EnvExtras> change, bool merge = true)
    {
        if (filling) return;
        int k = view!.Selected;
        State.Change(StepName(what), e =>
        {
            if (k < 0 || k >= e.Spheres.Count) change(e.Extras);
            else change(e.Spheres[k].Env.Extras);
        }, merge ? $"{Target} {what}" : null);
    }

    // the additions a preset names into the map's
    static void TakeExtras(EnvExtras into, EnvExtras from)
    {
        if (from.Water is { } w) into.Water = w;
        if (from.Weather is { } weather) into.Weather = weather;
        if (from.Zenith is { } z) into.Zenith = (float[])z.Clone();
        if (from.Exposure is { } x) into.Exposure = x;
        if (from.Sun is { } s) into.Sun = s;
        if (from.Day is { } d) into.Day = d.Clone();
        if (from.Spells is { } sp) into.Spells = sp.Clone();
    }

    // the values the Light tab shows (the map's, the chosen hour's, or the chosen zone's with the map's where it names none)
    EnvData ShownValues()
    {
        var env = State.Env;
        int h = view!.SelectedHour;
        if (h >= 0 && env.Extras.Day is { } d && h < d.Hours.Count) return d.Hours[h].Values;
        return env;
    }

    // ── Showing the additions ────────────────────────────────────────────────────────────────────────────────────────

    void FillExtras(bool original)
    {
        if (view is null || waterNamed is null) return;
        var env = State.Env;
        int k = view.Selected;
        bool hour = view.SelectedHour >= 0;
        var x = k >= 0 && k < env.Spheres.Count ? env.Spheres[k].Env.Extras : env.Extras;
        var map = env.Extras;
        // a zone's value it does not name shows the map's
        var water = x.Water ?? (k >= 0 ? map.Water : null) ?? DefaultWater();
        waterNamed.ButtonPressed = x.Water is not null;
        waterColour!.Color = new Color(water.Red, water.Green, water.Blue);
        waterStrength!.Value = water.Strength;
        var zenith = x.Zenith ?? (k >= 0 ? map.Zenith : null) ?? DefaultZenith();
        zenithNamed!.ButtonPressed = x.Zenith is not null;
        zenithColour!.Color = ColourOf(zenith);
        exposureNamed!.ButtonPressed = x.Exposure is not null;
        exposureValue!.Value = x.Exposure ?? (k >= 0 ? map.Exposure : null) ?? 1;
        sunNamed!.ButtonPressed = x.Sun is not null;
        sunValue!.Value = x.Sun ?? (k >= 0 ? map.Sun : null) ?? 0;
        Lock(waterColour, x.Water is null, original);
        Lock(waterStrength, x.Water is null, original);
        Lock(zenithColour, x.Zenith is null, original);
        Lock(exposureValue, x.Exposure is null, original);
        Lock(sunValue, x.Sun is null, original);

        var weather = x.Weather ?? (k >= 0 ? map.Weather : null) ?? new EnvWeather(KindAt(0), 0);
        weatherNamed!.ButtonPressed = x.Weather is not null;
        weatherKind!.Select(Math.Max(0, kindList.ToList().FindIndex(kd => kd.Id == weather.Kind)));
        weatherStrength!.Value = weather.Strength;
        windHeading!.Value = weather.WindHeading;
        windSpeed!.Value = weather.WindSpeed;
        foreach (var c in new Control[] { weatherKind, weatherStrength, windHeading, windSpeed }) Lock(c, x.Weather is null, original);

        // the spells and the day are the map's
        mapWeather!.Visible = k < 0 && !hour;
        var spells = map.Spells;
        spellList!.Clear();
        foreach (var s in spells?.Fixed ?? [])
            spellList.AddItem(string.Format(CultureInfo.InvariantCulture, Locale.Fetch("!core.mapeditor.environment.spell"), s.From, s.From + s.Length,
                KindName(s.Weather.Kind), s.Weather.Strength));
        int count = spells?.Fixed.Count ?? 0;
        if (spell >= count) spell = -1;
        if (spell >= 0) spellList.Select(spell);
        removeSpell!.Disabled = spell < 0;
        spellRows!.Visible = spell >= 0;
        if (spell >= 0)
        {
            var s = spells!.Fixed[spell];
            spellKind!.Select(Math.Max(0, kindList.ToList().FindIndex(kd => kd.Id == s.Weather.Kind)));
            spellFrom!.Value = s.From;
            spellLength!.Value = s.Length;
            spellStrength!.Value = s.Weather.Strength;
            spellWind!.Value = s.Weather.WindHeading;
            spellWindSpeed!.Value = s.Weather.WindSpeed;
            foreach (var c in new Control[] { spellKind, spellFrom, spellLength, spellStrength, spellWind, spellWindSpeed }) Lock(c, false, original);
        }
        var random = spells?.Random;
        randomOn!.ButtonPressed = random is not null;
        randomOn.Disabled = original && random is null;
        randomEvery!.Value = random?.Every ?? 20;
        randomLength!.Value = random?.Length ?? 4;
        randomMin!.Value = random?.MinStrength ?? 0.3;
        randomMax!.Value = random?.MaxStrength ?? 1;
        randomWind!.Value = random?.Wind ?? 0;
        foreach (var c in new Control[] { randomEvery, randomLength, randomMin, randomMax, randomWind }) Lock(c, random is null, original);
        foreach (var (id, box) in randomKinds)
        {
            box.ButtonPressed = random?.Kinds.Contains(id) == true;
            box.Disabled = random is null || original;
        }

        var day = map.Day;
        dayOn!.ButtonPressed = day is not null;
        dayOn.Disabled = original && day is null;
        dayLength!.Value = day?.Length ?? 24;
        dayStart!.Value = day?.Start ?? Context.Render.GameSettings().LocalTime;
        fixedOn!.ButtonPressed = day?.Fixed is not null;
        fixedOn.Disabled = day is null || original;
        fixedHour!.Value = day?.Fixed ?? day?.Start ?? 12;
        Lock(dayLength, day is null || day.Fixed is not null, original);
        Lock(dayStart, day is null, original);
        Lock(fixedHour, day?.Fixed is null, original);
        removeHour!.Disabled = !hour;

        // the boxes that name a value: for the map or a zone, not for an hour; in the Original format only to take one away
        foreach (var box in new[] { waterNamed, zenithNamed, exposureNamed, sunNamed, weatherNamed })
        {
            box.Disabled = hour || (original && !box.ButtonPressed);
            box.TooltipText = Locale.Fetch(original ? "!core.mapeditor.remakeonly" : k >= 0 ? "!core.mapeditor.environment.names.tip" : "!core.mapeditor.environment.extranames.tip");
        }
        foreach (var c in remakeOnly)
            if (c is BaseButton b) b.Disabled = original;
        foreach (var note in remakeNotes) note.Visible = original;
        FillPreview();
    }

    static void Lock(Control c, bool unnamed, bool original)
    {
        bool locked = unnamed || original;
        switch (c)
        {
            case SpinBox spin: spin.Editable = !locked; break;
            case BaseButton button: button.Disabled = locked; break;
        }
    }

    // ── Controls ─────────────────────────────────────────────────────────────────────────────────────────────────────

    VBoxContainer Tab(string title) => new() { Name = Locale.Fetch(title) };

    static Label Label(string text) => new() { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };

    Label Note(string text, bool always = false)
    {
        var l = new Label
        {
            Text = Locale.Fetch(text), AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            Modulate = new Color(1, 1, 1, 0.7f), CustomMinimumSize = new Vector2(300, 0),
        };
        if (!always) remakeNotes.Add(l);
        return l;
    }

    CheckBox Named(Action<bool> set)
    {
        var box = new CheckBox { Text = Locale.Fetch("!core.mapeditor.environment.names"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.Toggled += on => { if (!filling) set(on); };
        return box;
    }

    CheckBox Check(string text, Action<bool> set)
    {
        var box = new CheckBox { Text = text.StartsWith('!') ? Locale.Fetch(text) : text, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.Toggled += on => { if (!filling) set(on); };
        return box;
    }

    static void ExtraRow(GridContainer grid, string label, Control control, CheckBox? named)
    {
        grid.AddChild(new Label { Text = Locale.Fetch(label), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        grid.AddChild(control);
        grid.AddChild(named is null ? new Control() : named);
    }
}
