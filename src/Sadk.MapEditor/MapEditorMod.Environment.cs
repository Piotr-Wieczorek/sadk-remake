using Core.MapEditor.Modes;
using Sadk.Engine.Intents;
using Sadk.Engine.Text;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// Edit, Environment and Edit, Water shader (docs/remake/map-editor.md §3.3, §3 Edit): the dialogs
/// (<see cref="EnvironmentDialog"/>, <see cref="WaterDialog"/>), the Zones mode the Environment dialog chooses
/// (<see cref="ZonesMode"/>, no key and no icon of its own: the sun's icon opens the dialog), the status bar's Zone field, and
/// the environment's view of every open editor (<see cref="EnvironmentView"/>: the edited environment and water preset shown).
/// </summary>
public sealed partial class MapEditorMod
{
    /// <summary>
    /// The status bar's Zone field (map-editor.md §2): the environment zones at the cursor with their weights.
    /// </summary>
    public const string ZoneFieldId = "core.mapeditor.status.zone";

    partial void LoadEnvironment(List<IDisposable> registrations)
    {
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(EnvironmentDialog.DialogId, "!core.mapeditor.environment.title", 400,
            c => new EnvironmentDialog(c))));
        registrations.Add(MapEditorParts.Dialogs.Register(new EditorDialogType(WaterDialog.DialogId, "!core.mapeditor.water.title", 500,
            c => new WaterDialog(c))));
        registrations.Add(MapEditorParts.Modes.Register(new EditorModeType(ZonesMode.Id, "!core.mapeditor.mode.zones", 1900, c => new ZonesMode(c))));
        registrations.Add(MapEditorParts.StatusFields.Register(new StatusField(ZoneFieldId, "!" + ZoneFieldId, 900, false, ZoneAt)));
        // the environment's presets in the original's .bin form (DnG-AdK-Mapedit's among them)
        registrations.Add(Dialogs.EditorPresets.RegisterReader(EnvironmentPresets.Kind, ".bin", EnvironmentPresets.FromBin));
        MapEditorParts.Opened += ShowEnvironment;
        MapEditorParts.Closing += EnvironmentView.Close;
        registrations.Add(new Unsubscribe(() =>
        {
            MapEditorParts.Opened -= ShowEnvironment;
            MapEditorParts.Closing -= EnvironmentView.Close;
        }));
    }

    static void ShowEnvironment(EditorContext c) => EnvironmentView.Of(c);

    // the zones whose blend reaches the cursor, with their weight before the share (MapEnvData::Update S 006ae700)
    static string? ZoneAt(EditorContext c, EditorPoint? at)
    {
        if (at is not { } p || c.Session.Environment is not { } state) return null;
        var (x, z) = ZoneSpace.FromGodot(p.Position);
        var parts = new List<string>();
        var zones = state.Env.Spheres;
        for (int k = 0; k < zones.Count; k++)
        {
            var s = zones[k];
            float d = MathF.Sqrt((s.CentreX - x) * (s.CentreX - x) + (s.CentreZ - z) * (s.CentreZ - z));
            if (d > s.Outer) continue;
            float w = d <= s.Inner || s.Outer <= s.Inner ? 1 : 1 - (d - s.Inner) / (s.Outer - s.Inner);
            if (s.Blend == EnvBlend.Smooth) w = w * w * (3 - 2 * w);
            parts.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture, Locale.Fetch("!core.mapeditor.status.zone.one"), k + 1, w * 100));
        }
        return parts.Count == 0 ? Locale.Fetch("!core.mapeditor.status.zone.none") : string.Join(", ", parts);
    }

    /// <summary>
    /// <c>core.mapeditor.water.set {preset}</c>: the open map's water preset (the index of a <c>graphics.xml</c>
    /// <c>&lt;WaterProperty&gt;</c>) set as Edit, Water shader sets it, one undo step; for script flows and mods.
    /// </summary>
    [Handler("core.mapeditor.water.set")]
    void SetWater(WaterPresetParams p)
    {
        if (View?.Context is not { } c || c.Edit.Open is not null || c.Edit.WaterPreset == p.Preset) return;
        c.BeginEdit("!core.mapeditor.water.step");
        c.Edit.SetWaterPreset(p.Preset);
        c.EndEdit();
    }

    /// <summary>
    /// <c>core.mapeditor.environment.zone {x, z, inner, outer, partial?}</c>: a zone added to the open map's environment at a
    /// point of the original's axes (the map's values; with <c>partial</c> naming only its fog), one undo step; for script flows
    /// and mods.
    /// </summary>
    [Handler("core.mapeditor.environment.zone")]
    void AddZone(ZoneParams p)
    {
        if (View?.Context is not { } c) return;
        var state = EnvironmentView.Of(c).State;
        state.Change("!core.mapeditor.environment.step.addzone", e =>
        {
            var values = e.Clone();
            values.Spheres.Clear();
            values.Skydome = values.Heading = values.Elevation = 0;
            values.Extras = new EnvExtras(); // a zone sets none of the remake's additions until the map maker gives it one
            if (p.Partial) values.Sets = EnvFields.Fog;
            e.Spheres.Add(new EnvSphere(p.X, p.Z, p.Inner, Math.Max(p.Outer, p.Inner), values));
        });
    }
}

/// <summary>
/// The parameters of <c>core.mapeditor.water.set</c>: the water preset's index.
/// </summary>
public sealed record WaterPresetParams(int Preset);

/// <summary>
/// The parameters of <c>core.mapeditor.environment.zone</c>: the centre in the original's axes, the radii, and whether the zone
/// names only its fog.
/// </summary>
public sealed record ZoneParams(float X, float Z, float Inner, float Outer, bool Partial = false);
