using System.Globalization;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Text;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// Edit, Water shader (<c>core.mapeditor.water</c>, docs/remake/map-editor.md §3, Edit): the map's water look. What the original
/// keeps per map for its water is one number, MapInfo's water preset (<c>+0x1cc</c>, map-format.md §4.2), whose only reader is
/// <c>S2CG::CMapRenderer::InitForMap</c> S 006883e0 → <c>WorldRenderer::SetWaterPreset</c> S 006a66e0: the index of one of
/// <c>graphics.xml</c>'s <c>&lt;WaterProperty&gt;</c> presets (its two normal maps, its shallow and deep colours; an index out
/// of range is preset 0). The map's <c>.bin</c> holds nothing of the water [known: <c>MapEnvData::LoadBin</c> S 006aea80].
/// The dialog lists the presets with their values and sets the index through set-up mode
/// (<see cref="Core.Game.Editing.MapEditing.SetWaterPreset"/>): one undo step, saved in the map's <c>.s2m</c> in both formats,
/// the water and the ground under it drawn with the preset at once. The water's colour of its own comes with the environment's
/// remake extras (version 3).
/// </summary>
[ModApi(Since = "0.3")]
public sealed class WaterDialog(EditorContext c) : EditDialog(c, "!core.mapeditor.water.title")
{
    public const string DialogId = "core.mapeditor.water";

    ItemList? list;
    Label? about;
    bool filling;

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override bool HasApply => false;
    protected override Vector2I Size => new(480, 440);

    protected override string? Apply(EditScope where) => null;

    List<WaterPreset> WaterPresets => Context.Shown.Settings.WaterPresets;

    protected override Control BuildContent()
    {
        EnvironmentView.Of(Context);
        var box = new VBoxContainer();
        box.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.water.about"), AutowrapMode = TextServer.AutowrapMode.WordSmart,
            AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
        list = new ItemList { CustomMinimumSize = new Vector2(0, 130), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        list.ItemSelected += i => { if (!filling) Choose((int)i); };
        box.AddChild(list);
        about = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(about);
        Context.Session.History.Changed += Fill;
        Fill();
        return box;
    }

    protected override void OnClosing() => Context.Session.History.Changed -= Fill;

    /// <summary>
    /// Sets the map's water preset as one undo step; false when it is the map's already or the editor has an edit open.
    /// </summary>
    public bool Choose(int preset)
    {
        if (Context.Edit.Open is not null || preset == Context.Edit.WaterPreset) return false;
        Context.BeginEdit("!core.mapeditor.water.step");
        Context.Edit.SetWaterPreset(preset);
        Context.EndEdit();
        Say(string.Format(Locale.Fetch("!core.mapeditor.water.set"), preset < WaterPresets.Count ? WaterPresets[preset].Name : preset.ToString(CultureInfo.InvariantCulture)));
        return true;
    }

    static ImageTexture Swatch(float[]? c)
    {
        var image = Image.CreateEmpty(14, 14, false, Image.Format.Rgba8);
        image.Fill(c is { Length: >= 3 } ? new Color(c[0], c[1], c[2]) : new Color(0, 0, 0, 0));
        return ImageTexture.CreateFromImage(image);
    }

    static string Numbers(float[]? v) => v is null ? "–" : string.Join(" ", v.Select(f => f.ToString("0.##", CultureInfo.InvariantCulture)));

    void Fill()
    {
        if (list is null || about is null) return;
        filling = true;
        try
        {
            list.Clear();
            int index = Context.Edit.WaterPreset;
            foreach (var p in WaterPresets) list.AddItem(p.Name, Swatch(p.WaterColor));
            int shown = index >= 0 && index < WaterPresets.Count ? index : 0;
            if (WaterPresets.Count > 0) list.Select(shown);
            if (WaterPresets.Count == 0)
            {
                about.Text = Locale.Fetch("!core.mapeditor.water.none");
                return;
            }
            var p0 = WaterPresets[shown];
            about.Text = (index != shown ? string.Format(Locale.Fetch("!core.mapeditor.water.outofrange"), index) + "\n" : "")
                + string.Format(Locale.Fetch("!core.mapeditor.water.values"), Numbers(p0.WaterColor), Numbers(p0.WaveColor),
                    Numbers(p0.Opacity), p0.ReflectionFactor?.ToString("0.##", CultureInfo.InvariantCulture) ?? "–",
                    Numbers(p0.ShallowColor), Numbers(p0.DeepColor));
        }
        finally { filling = false; }
    }
}
