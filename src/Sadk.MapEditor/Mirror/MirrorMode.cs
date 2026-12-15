using System.Globalization;
using Core.Game.Rendering;
using Core.MapEditor.Dialogs;
using Core.MapEditor.Shaping;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Mirror;

/// <summary>
/// Mirror (I; docs/remake/map-editor.md §3.4): a fair multiplayer map from one part of it, or a part of the map turned over. The
/// remake's own mode, beside Copy and Rotate, whose transforms it shares; the original editor has no mirror.
/// <list type="bullet">
/// <item><b>Make the map fair</b> (<see cref="MirrorPlan"/>): the symmetry (<see cref="MirrorSymmetry"/>) is chosen by its players,
/// its kind of copy and its lines, shown in a picture of the map (<see cref="SymmetryPicture"/>) with its name and what it does on
/// this map, the centre's cell below it (<see cref="MirrorFits.At(MirrorSymmetry, MapPos)"/>, at first the map's middle), the presets as shortcuts below
/// that; the parts are drawn on the map and the minimap, the original white, the copies blue, a copy switched off faint, the
/// start positions the copies make numbered in blue. A left click on a copy switches it, on the original (or Enter, or the panel's
/// button) applies; a right click (or a click on the picture) makes the part under the cursor the original.</item>
/// <item><b>Turn a part over</b> (<see cref="PartTurn"/>): a left drag draws the rectangle (or the panel's from–to cells); with
/// "Put back where it was" off a left click outside it sets where its centre lands, drawn as a blue frame; a left click inside it
/// (or Enter) applies; a right click lets the rectangle go.</item>
/// </list>
/// The panel's lower half is what it applies to: Copy's layers and height (<see cref="PasteOptionsPanel"/>, listing the original
/// part's types), start positions, harbours and ship routes; Apply is one undo step (<see cref="MirrorApply"/>). [TODO] Choosing
/// the original with a click on the minimap (map-editor.md §3.4; the minimap's click moves the view).
/// </summary>
public sealed class MirrorMode : EditorMode
{
    /// <summary>
    /// The mode's id.
    /// </summary>
    public const string Id = "core.mapeditor.mirror";

    internal static readonly Color Source = new(1, 1, 1);
    internal static readonly Color Target = new(0.35f, 0.6f, 1f);
    const float Faint = 0.07f;

    // kept while the editor runs, as the other modes keep their options
    static bool turning;
    static MirrorSymmetry? symmetry;
    static MapPos? centre;
    static readonly MirrorRows rows = new();
    static readonly PartTurn part = new() { From = new MapPos(-1, -1), To = new MapPos(-1, -1) };
    static bool hasPart;

    readonly PasteOptionsPanel panel;
    readonly Func<int, Color> palette;
    MirrorPlan? plan;
    readonly Dictionary<(int Part, int Row), int> numbers = new();
    MapPos? dragFrom;
    Node3D? drawing;
    bool drawStale = true;
    MapCopy? listed;
    VBoxContainer? fairBox, turnBox, copiesBox;
    GridContainer? playersGrid;
    Label? fitLine, recommend, report, symmetryName, spotsLine;
    OptionButton? fitChoice, whatChoice;
    readonly List<(MirrorPreset Preset, Button Button)> shortcuts = new();
    readonly List<Control> pictures = new();
    readonly List<(int Parts, Button Button)> playerButtons = new();
    Button? mirroredButton, turnedButton;
    HBoxContainer? linesRow;
    SpinBox? centreX, centreY;
    Button? middle;
    bool showingCentre;
    SpinBox? fromX, fromY, toX, toY, atX, atY;
    CheckBox? inPlace;

    /// <summary>
    /// The widest seam the panel's slider offers, in cells (<see cref="MirrorRows.Seam"/>).
    /// </summary>
    public static int MaxSeam { get; set; } = 8;

    /// <summary>
    /// Mirror's choices kept between sessions and runs (<see cref="ToolMemory"/>): what to do, the symmetry, the rows of what it
    /// applies to (start positions, harbours and routes, zones, the seam) and the flips of a part turned over; not the centre and the
    /// rectangle, which belong to one map.
    /// </summary>
    internal static void Keep(EditorContext c)
    {
        var m = c.Memory;
        m.Keep("mirror.turnpart", () => turning, v => turning = v);
        m.Keep("mirror.symmetry", () => symmetry is { } s ? $"{s.Parts},{(s.Turned ? 1 : 0)},{s.Angle}" : null, v =>
        {
            var f = v.Split(',');
            if (f.Length == 3 && int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int parts)
                && int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int angle)
                && new MirrorSymmetry(parts, f[1] == "1", angle) is { IsValid: true } s)
                symmetry = s;
        });
        m.Keep("mirror.starts", () => rows.Starts, v => rows.Starts = v);
        m.Keep("mirror.harbours", () => rows.Harbours, v => rows.Harbours = v);
        m.Keep("mirror.zones", () => rows.Zones, v => rows.Zones = v);
        m.Keep("mirror.seam", () => rows.Seam, v => rows.Seam = Math.Min(v, MaxSeam));
        m.Keep("mirror.turn.flipx", () => part.FlipX, v => part.FlipX = v);
        m.Keep("mirror.turn.flipy", () => part.FlipY, v => part.FlipY = v);
    }

    public MirrorMode(EditorContext context) : base(context)
    {
        panel = new PasteOptionsPanel(() => Context.Shaping.Paste, () => { }) { Context = context };
        palette = MatchView.PlayerPalette(context.Render);
        Context.MapEdited += OnMapEdited;
    }

    public override string Help => turning ? "!core.mapeditor.mirror.turn.help" : "!core.mapeditor.mirror.fair.help";

    MirrorPlan Plan
    {
        get
        {
            if (centre is { } c && !Context.Map.InMap(c)) centre = null;
            if (plan is null || plan.Width != Context.Map.Width || plan.Height != Context.Map.Height || plan.Symmetry != Chosen
                || plan.Centre != centre)
            {
                var old = plan;
                plan = new MirrorPlan(Context.Map.Width, Context.Map.Height, Chosen, centre);
                if (old is not null && old.Parts == plan.Parts)
                {
                    plan.Original = old.Original;
                    if (old.Symmetry == plan.Symmetry) Array.Copy(old.Targets, plan.Targets, plan.Targets.Length);
                }
                else if (Context.Edit.StartPositions.Count > 0 && plan.PartOf(Context.Edit.StartPositions[0]) is var p and >= 0)
                    plan.Original = p;
                DefaultNumbers();
            }
            return plan;
        }
    }

    void OnMapEdited(GridRect _)
    {
        listed = null;
        Changed();
    }

    void Changed()
    {
        drawStale = true;
        foreach (var picture in pictures)
            if (GodotObject.IsInstanceValid(picture)) picture.QueueRedraw();
        RedrawCursor();
    }

    // the symmetry chosen, at first the half turn cut so it splits the map's longer side
    MirrorSymmetry Chosen => symmetry ??= MirrorSymmetry.Of(MirrorPreset.HalfTurn, MirrorPlan.SplitsAcross(Context.Map.Width, Context.Map.Height));

    // the symmetry a shortcut chooses: the half turn keeps its cut when it is the half turn already
    MirrorSymmetry ShortcutOf(MirrorPreset shown) =>
        shown == MirrorPreset.HalfTurn && Chosen.Preset == MirrorPreset.HalfTurn ? Chosen
            : MirrorSymmetry.Of(shown, MirrorPlan.SplitsAcross(Context.Map.Width, Context.Map.Height));

    // the plan a picture shows: the mode's own for the chosen symmetry, else the one choosing it would make
    MirrorPlan PictureOf(MirrorSymmetry shown)
    {
        var p = Plan;
        if (shown == p.Symmetry) return p;
        var sample = new MirrorPlan(p.Width, p.Height, shown, centre);
        if (sample.Parts == p.Parts) sample.Original = p.Original;
        else if (Context.Edit.StartPositions.Count > 0 && sample.PartOf(Context.Edit.StartPositions[0]) is var k and >= 0) sample.Original = k;
        return sample;
    }

    // the ways the chosen symmetry lies: about the chosen centre one, else its ways about the map's middle
    IReadOnlyList<MirrorFit> Fits() =>
        centre is { } c ? [MirrorFits.At(Chosen, c)] : MirrorFits.Of(Chosen, Context.Map.Width, Context.Map.Height);

    // ── The panel ────────────────────────────────────────────────────────────────────────────────────────────────────

    public override Control? Options()
    {
        var box = new VBoxContainer();
        box.AddChild(new Label { Text = "!core.mapeditor.mirror.what", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        whatChoice = DialogRows.Choice(["!core.mapeditor.mirror.fair", "!core.mapeditor.mirror.turn"], turning ? 1 : 0, i =>
        {
            turning = i == 1;
            ShowBoxes();
            Changed();
        });
        box.AddChild(Narrow(whatChoice));
        fairBox = BuildFair();
        turnBox = BuildTurn();
        box.AddChild(fairBox);
        box.AddChild(turnBox);
        box.AddChild(new HSeparator());
        box.AddChild(new Label { Text = "!core.mapeditor.mirror.applies", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        box.AddChild(panel.Build(flips: false, replace: false));
        box.AddChild(OptionRows.Check("!core.mapeditor.mirror.starts", rows.Starts, on =>
        {
            rows.Starts = on;
            Changed();
        }));
        box.AddChild(OptionRows.Check("!core.mapeditor.mirror.harbours", rows.Harbours, on => rows.Harbours = on));
        box.AddChild(OptionRows.Check("!core.mapeditor.mirror.zones", rows.Zones, on => rows.Zones = on));
        var seam = OptionRows.Slider("!core.mapeditor.mirror.seam", 0, MaxSeam, () => rows.Seam, v => rows.Seam = v);
        seam.TooltipText = "!core.mapeditor.mirror.seam.tip";
        box.AddChild(seam);
        var apply = new Button { Text = "!core.mapeditor.mirror.apply" };
        apply.Pressed += Apply;
        box.AddChild(apply);
        report = new Label { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(report);
        ShowBoxes();
        FillFair();
        FillTurn();
        ShowSource();
        return box;
    }

    // a choice that never widens the narrow tool panel: its text cut to the panel's width
    static OptionButton Narrow(OptionButton b)
    {
        b.FitToLongestItem = false;
        b.ClipText = true;
        b.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        b.CustomMinimumSize = new Vector2(80, 0);
        return b;
    }

    void ShowBoxes()
    {
        if (fairBox is not null) fairBox.Visible = !turning;
        if (turnBox is not null) turnBox.Visible = turning;
        listed = null;
        ShowSource();
    }

    VBoxContainer BuildFair()
    {
        var box = new VBoxContainer();
        playerButtons.Clear();
        shortcuts.Clear();
        pictures.Clear();
        box.AddChild(Heading("!core.mapeditor.mirror.symmetry"));
        // players: the number of parts
        var players = new HBoxContainer();
        var playerGroup = new ButtonGroup();
        foreach (int n in MirrorSymmetry.PartCounts)
        {
            var b = Toggle(n.ToString(System.Globalization.CultureInfo.InvariantCulture), playerGroup);
            b.Pressed += () => ChooseSymmetry(MirrorSymmetry.Nearest(n, Chosen.Turned, Chosen.Angle));
            players.AddChild(b);
            playerButtons.Add((n, b));
        }
        box.AddChild(Row("!core.mapeditor.mirror.parts", players));
        // copies: mirrored or turned
        var copies = new HBoxContainer();
        var copyGroup = new ButtonGroup();
        mirroredButton = Toggle(Locale.Fetch("!core.mapeditor.mirror.mirrored"), copyGroup);
        mirroredButton.Pressed += () => ChooseSymmetry(MirrorSymmetry.Nearest(Chosen.Parts, false, Chosen.Angle));
        turnedButton = Toggle(Locale.Fetch("!core.mapeditor.mirror.turned"), copyGroup);
        turnedButton.Pressed += () => ChooseSymmetry(MirrorSymmetry.Nearest(Chosen.Parts, true, Chosen.Angle));
        copies.AddChild(mirroredButton);
        copies.AddChild(turnedButton);
        box.AddChild(Row("!core.mapeditor.mirror.copykind", copies));
        // lines: the angles this number of parts and kind of copy offer, filled by FillFair
        linesRow = new HBoxContainer();
        linesRow.AddThemeConstantOverride("separation", 3);
        box.AddChild(Row("!core.mapeditor.mirror.lines", linesRow));
        // the symmetry on this map, its name and what it does here
        var picture = new SymmetryPicture(() => Plan, large: true)
        {
            CustomMinimumSize = new Vector2(0, 190), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
            MouseFilter = Control.MouseFilterEnum.Stop, TooltipText = "!core.mapeditor.mirror.picture.tip",
            Picked = MakeOriginal,
        };
        box.AddChild(picture);
        pictures.Add(picture);
        symmetryName = Wrapped();
        box.AddChild(symmetryName);
        fitLine = Wrapped();
        box.AddChild(fitLine);
        spotsLine = Wrapped();
        box.AddChild(spotsLine);
        fitChoice = new OptionButton { AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, TooltipText = "!core.mapeditor.mirror.fit.tip" };
        fitChoice.ItemSelected += i =>
        {
            var fits = Fits();
            if (i >= 0 && i < fits.Count) Plan.Fit = fits[(int)i];
            FillFair();
            Changed();
        };
        box.AddChild(Narrow(fitChoice));
        recommend = Wrapped();
        box.AddChild(recommend);
        // the centre the lines go through (the maintainer's tester, 2026-12-11)
        int w = Context.Map.Width - 1, h = Context.Map.Height - 1;
        centreX = DialogRows.Number(0, w, 1, 0, _ => CentreTyped());
        centreY = DialogRows.Number(0, h, 1, 0, _ => CentreTyped());
        box.AddChild(Pair("!core.mapeditor.mirror.centre", centreX, centreY));
        middle = new Button { Text = "!core.mapeditor.mirror.centre.middle", TooltipText = "!core.mapeditor.mirror.centre.tip" };
        middle.Pressed += () =>
        {
            centre = null;
            CentreChanged();
        };
        box.AddChild(middle);
        // the presets as shortcuts (DnG's mirroring tool shows its presets as pictures), four to a row, the chosen one framed
        box.AddChild(Heading("!core.mapeditor.mirror.shortcuts"));
        var grid = new GridContainer { Columns = 4 };
        grid.AddThemeConstantOverride("h_separation", 4);
        grid.AddThemeConstantOverride("v_separation", 2);
        var group = new ButtonGroup();
        foreach (var shown in Enum.GetValues<MirrorPreset>())
        {
            var cell = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
            cell.AddThemeConstantOverride("separation", 0);
            var b = new Button
            {
                ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None,
                CustomMinimumSize = new Vector2(0, 44), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill,
                TooltipText = PresetText(shown), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            };
            Framed(b);
            var small = new SymmetryPicture(() => PictureOf(ShortcutOf(shown)), large: false) { MouseFilter = Control.MouseFilterEnum.Ignore };
            small.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            small.OffsetLeft = small.OffsetTop = 3;
            small.OffsetRight = small.OffsetBottom = -3;
            b.AddChild(small);
            b.Pressed += () => ChooseSymmetry(ShortcutOf(shown));
            cell.AddChild(b);
            cell.AddChild(Caption($"!core.mapeditor.mirror.short.{KeyOf(shown)}"));
            grid.AddChild(cell);
            shortcuts.Add((shown, b));
            pictures.Add(small);
        }
        box.AddChild(grid);
        box.AddChild(new HSeparator());
        box.AddChild(new Label { Text = "!core.mapeditor.mirror.copies", AutowrapMode = TextServer.AutowrapMode.WordSmart });
        copiesBox = new VBoxContainer();
        box.AddChild(copiesBox);
        box.AddChild(new Label { Text = "!core.mapeditor.mirror.players", AutowrapMode = TextServer.AutowrapMode.WordSmart, TooltipText = "!core.mapeditor.mirror.players.tip", MouseFilter = Control.MouseFilterEnum.Pass });
        playersGrid = new GridContainer();
        box.AddChild(playersGrid);
        return box;
    }

    static readonly Color Accent = new(0.98f, 0.78f, 0.35f);

    // the chosen one of a row of toggles framed in the panel's accent colour; made when first drawn, so the kept choices
    // (Keep, from the editor's context) touch no Godot object
    static StyleBoxFlat? chosenStyle;

    static StyleBoxFlat ChosenStyle => chosenStyle is not null && GodotObject.IsInstanceValid(chosenStyle) ? chosenStyle : chosenStyle = ChosenFrame();

    static StyleBoxFlat ChosenFrame()
    {
        var frame = new StyleBoxFlat
        {
            BgColor = new Color(1, 1, 1, 0.1f), BorderColor = Accent,
            CornerRadiusTopLeft = 4, CornerRadiusTopRight = 4, CornerRadiusBottomLeft = 4, CornerRadiusBottomRight = 4,
        };
        frame.SetBorderWidthAll(2);
        return frame;
    }

    static T Framed<T>(T b) where T : Button
    {
        b.AddThemeStyleboxOverride("pressed", ChosenStyle);
        b.AddThemeStyleboxOverride("hover_pressed", ChosenStyle);
        return b;
    }

    static Label Wrapped() => new() { AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };

    // a heading of the panel's blocks: its text and a line to the right
    static HBoxContainer Heading(string text)
    {
        var row = new HBoxContainer();
        var label = new Label { Text = text, Modulate = new Color(1, 1, 1, 0.65f) };
        label.AddThemeFontSizeOverride("font_size", 12);
        row.AddChild(label);
        row.AddChild(new HSeparator { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        return row;
    }

    // a row of the symmetry's block: its name, then its buttons filling the rest
    static HBoxContainer Row(string text, Control control)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = text, CustomMinimumSize = new Vector2(64, 0) });
        control.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        row.AddChild(control);
        return row;
    }

    static Button Toggle(string text, ButtonGroup group) => Framed(new Button
    {
        Text = text, ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None,
        SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
        ClipText = true, CustomMinimumSize = new Vector2(24, 0),
    });

    static Label Caption(string text)
    {
        var label = new Label
        {
            Text = text, HorizontalAlignment = HorizontalAlignment.Center, ClipText = true, Modulate = new Color(1, 1, 1, 0.7f),
            SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, CustomMinimumSize = new Vector2(10, 0),
        };
        label.AddThemeFontSizeOverride("font_size", 10);
        return label;
    }

    // the Lines row: a button per angle of this number of parts and kind of copy, the chosen one pressed, with its angle below
    void FillLines()
    {
        if (linesRow is null) return;
        foreach (var c in linesRow.GetChildren()) c.QueueFree();
        var s = Chosen;
        var group = new ButtonGroup();
        foreach (int angle in MirrorSymmetry.Angles(s.Parts, s.Turned))
        {
            var cell = new VBoxContainer();
            cell.AddThemeConstantOverride("separation", 0);
            var option = new MirrorSymmetry(s.Parts, s.Turned, angle);
            var b = new Button
            {
                ToggleMode = true, ButtonGroup = group, FocusMode = Control.FocusModeEnum.None, CustomMinimumSize = new Vector2(30, 30),
                ButtonPressed = angle == s.Angle, TooltipText = NameOf(option),
                AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            };
            Framed(b);
            var icon = new LinesIcon(option) { MouseFilter = Control.MouseFilterEnum.Ignore };
            icon.SetAnchorsPreset(Control.LayoutPreset.FullRect);
            icon.OffsetLeft = icon.OffsetTop = 3;
            icon.OffsetRight = icon.OffsetBottom = -3;
            b.AddChild(icon);
            b.Pressed += () => ChooseSymmetry(option);
            cell.AddChild(b);
            var caption = Caption(Locale.Fetch($"!core.mapeditor.mirror.angle.short.{angle}"));
            caption.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            caption.ClipText = false;   // two or three buttons in a row of their own: the word has the room
            cell.AddChild(caption);
            linesRow.AddChild(cell);
        }
    }

    static string KeyOf(MirrorPreset p) => p switch
    {
        MirrorPreset.LeftRight => "leftright",
        MirrorPreset.TopBottom => "topbottom",
        MirrorPreset.HalfTurn => "halfturn",
        MirrorPreset.QuartersMirrored => "quartersmirrored",
        MirrorPreset.QuartersTurned => "quartersturned",
        MirrorPreset.Tilted30 => "tilted30",
        MirrorPreset.Tilted60 => "tilted60",
        _ => "tiltedquarters",
    };

    static string PresetText(MirrorPreset p) =>
        string.Format(Locale.Fetch($"!core.mapeditor.mirror.preset.{KeyOf(p)}"), MirrorFits.Players(p));

    static string AngleName(int angle) => Locale.Fetch($"!core.mapeditor.mirror.angle.{(angle % 180 + 180) % 180}");

    /// <summary>
    /// A symmetry's name in the panel's words: its parts, its kind of copy and its lines.
    /// </summary>
    internal static string NameOf(MirrorSymmetry s) =>
        string.Format(Locale.Fetch($"!core.mapeditor.mirror.name.{(s.Turned ? "turned" : "mirrored")}{s.Parts}"),
            AngleName(s.Angle), AngleName(s.Angle + 90));

    void ChooseSymmetry(MirrorSymmetry chosen)
    {
        if (!chosen.IsValid) return;
        symmetry = chosen;
        FillFair();
        listed = null;
        ShowSource();
        Changed();
    }

    // a click on the picture: the part becomes the original
    void MakeOriginal(int k)
    {
        var p = Plan;
        if (k < 0 || k >= p.Parts || k == p.Original) return;
        p.Original = k;
        DefaultNumbers();
        FillFair();
        listed = null;
        ShowSource();
        Changed();
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.mirror.chosen"), PartName(k)));
    }

    void CentreTyped()
    {
        if (showingCentre || centreX is null || centreY is null) return;
        centre = new MapPos((int)centreX.Value, (int)centreY.Value);
        CentreChanged();
    }

    void CentreChanged()
    {
        FillFair();
        listed = null;
        ShowSource();
        Changed();
    }

    // the part's name: a half or a quarter of the map for the presets that fit between the cells, else the way it lies from the
    // centre (the minimap's top is the map's far side, its larger y)
    string PartName(int k)
    {
        var p = Plan;
        string key;
        if (p.Symmetry.AboutACell || p.Preset is null)
        {
            // the direction of the part's middle from upright, counter-clockwise, to the nearest of eight
            int middle = p.Symmetry.Angle + (2 * k + 1) * 180 / p.Parts;
            key = ((int)Math.Round(middle / 45.0) % 8) switch
            {
                0 => "wedgetop", 1 => "wedgetopleft", 2 => "wedgeleft", 3 => "wedgebottomleft",
                4 => "wedgebottom", 5 => "wedgebottomright", 6 => "wedgeright", _ => "wedgetopright",
            };
        }
        else key = p.Parts == 4 ? k switch { 0 => "bottomleft", 1 => "bottomright", 2 => "topleft", _ => "topright" }
            : p.Preset == MirrorPreset.TopBottom || p.Across ? (k == 0 ? "bottom" : "top")
            : k == 0 ? "left" : "right";
        return Locale.Fetch($"!core.mapeditor.mirror.part.{key}");
    }

    // the symmetry's rows: the players, the copies, the lines, its name, the fit's line and its choices, the building spots, the
    // recommendation, the centre, the shortcuts, the parts, the players table
    void FillFair()
    {
        if (fitLine is null || fitChoice is null || recommend is null || copiesBox is null) return;
        var p = Plan;
        var s = Chosen;
        int w = Context.Map.Width, h = Context.Map.Height;
        var fits = Fits();
        foreach (var (n, b) in playerButtons)
            if (GodotObject.IsInstanceValid(b)) b.SetPressedNoSignal(n == s.Parts);
        if (mirroredButton is not null && GodotObject.IsInstanceValid(mirroredButton))
        {
            mirroredButton.SetPressedNoSignal(!s.Turned);
            mirroredButton.Disabled = MirrorSymmetry.Angles(s.Parts, false).Count == 0;
        }
        if (turnedButton is not null && GodotObject.IsInstanceValid(turnedButton)) turnedButton.SetPressedNoSignal(s.Turned);
        FillLines();
        foreach (var (shown, b) in shortcuts)
            if (GodotObject.IsInstanceValid(b)) b.SetPressedNoSignal(s.Preset == shown);
        if (symmetryName is not null) symmetryName.Text = NameOf(s);
        if (spotsLine is not null) spotsLine.Text = Locale.Fetch(s.KeepsSpots ? "!core.mapeditor.mirror.spots.kept" : "!core.mapeditor.mirror.spots.turned");
        if (centreX is not null && centreY is not null)
        {
            var shown = centre ?? MirrorFits.Middle(w, h);
            showingCentre = true;
            centreX.MaxValue = w - 1;
            centreY.MaxValue = h - 1;
            centreX.Value = shown.X;
            centreY.Value = shown.Y;
            showingCentre = false;
        }
        if (middle is not null) middle.Disabled = centre is null;
        fitChoice.Clear();
        foreach (var f in fits) fitChoice.AddItem(FitText(f));
        int at = fits.ToList().IndexOf(p.Fit);
        if (at >= 0) fitChoice.Select(at);
        fitChoice.Visible = fits.Count > 1;
        int without = p.Unpartnered();
        // {3}: the turn the grid has not, for a resampled symmetry
        fitLine.Text = string.Format(Locale.Fetch($"!core.mapeditor.mirror.kind.{p.Fit.Kind.ToString().ToLowerInvariant()}"), w, h, without,
            360 / p.Parts);
        // the exact preset for two or four players on this map
        var best = MirrorFits.Recommended(s.Parts, h);
        recommend.Visible = s.Parts is 2 or 4;
        recommend.Text = best == s.Preset ? Locale.Fetch("!core.mapeditor.mirror.recommended.this")
            : string.Format(Locale.Fetch("!core.mapeditor.mirror.recommended.other"), PresetText(best));
        foreach (var c in copiesBox.GetChildren()) c.QueueFree();
        for (int k = 0; k < p.Parts; k++)
        {
            int part = k;
            var row = OptionRows.Check(k == p.Original
                    ? string.Format(Locale.Fetch("!core.mapeditor.mirror.original"), PartName(k))
                    : PartName(k), k == p.Original || p.Targets[k], on =>
            {
                p.Targets[part] = on;
                Changed();
            });
            row.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
            row.Disabled = k == p.Original;
            copiesBox.AddChild(row);
        }
        FillPlayers();
    }

    string FitText(MirrorFit f) => string.Join("; ", f.Text.Split('|').Select(Locale.Fetch));

    // the start positions of the original part, in their order
    List<int> Originals()
    {
        var p = Plan;
        var starts = Context.Edit.StartPositions;
        return Enumerable.Range(0, starts.Count).Where(i => p.PartOf(starts[i]) == p.Original).ToList();
    }

    // player 1's part gives the next numbers to the copies, in the parts' order (map-editor.md §3.4, Players)
    void DefaultNumbers()
    {
        numbers.Clear();
        if (plan is null) return;
        var originals = Originals();
        int n = originals.Count, j = 0;
        for (int k = 0; k < plan.Parts; k++)
        {
            int block = k == plan.Original ? 0 : ++j;
            for (int i = 0; i < n; i++) numbers[(k, i)] = block * n + i + 1;
        }
    }

    void FillPlayers()
    {
        if (playersGrid is null) return;
        foreach (var c in playersGrid.GetChildren()) c.QueueFree();
        var p = Plan;
        var originals = Originals();
        playersGrid.Columns = p.Parts;
        if (originals.Count == 0)
        {
            playersGrid.Columns = 1;
            playersGrid.AddChild(new Label { Text = "!core.mapeditor.mirror.players.none", AutowrapMode = TextServer.AutowrapMode.WordSmart });
            return;
        }
        // a row per part (the original first), a number per start position of the original part: six parts stay as narrow as two
        playersGrid.Columns = 1 + originals.Count;
        var order = Enumerable.Range(0, p.Parts).OrderBy(k => k == p.Original ? 0 : 1).ThenBy(k => k).ToList();
        foreach (int k in order)
        {
            playersGrid.AddChild(new Label { Text = PartName(k), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, ClipText = true,
                CustomMinimumSize = new Vector2(60, 0), SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
            for (int i = 0; i < originals.Count; i++)
            {
                var key = (k, i);
                playersGrid.AddChild(DialogRows.Number(1, 64, 1, numbers.GetValueOrDefault(key, 1), v =>
                {
                    numbers[key] = (int)v;
                    Changed();
                }));
            }
        }
    }

    VBoxContainer BuildTurn()
    {
        var box = new VBoxContainer();
        SpinBox Cell(int max, Action<int> set) => DialogRows.Number(0, max, 1, 0, v =>
        {
            set((int)v);
            hasPart = true;
            listed = null;
            ShowSource();
            Changed();
        });
        int w = Context.Map.Width - 1, h = Context.Map.Height - 1;
        fromX = Cell(w, v => part.From = part.From with { X = v });
        fromY = Cell(h, v => part.From = part.From with { Y = v });
        toX = Cell(w, v => part.To = part.To with { X = v });
        toY = Cell(h, v => part.To = part.To with { Y = v });
        atX = Cell(w, v => part.At = new MapPos(v, part.At?.Y ?? part.Centre.Y));
        atY = Cell(h, v => part.At = new MapPos(part.At?.X ?? part.Centre.X, v));
        box.AddChild(Pair("!core.mapeditor.mirror.turn.from", fromX, fromY));
        box.AddChild(Pair("!core.mapeditor.mirror.turn.to", toX, toY));
        box.AddChild(OptionRows.Check("!core.mapeditor.mirror.turn.flipx", part.FlipX, on =>
        {
            part.FlipX = on;
            Changed();
        }));
        box.AddChild(OptionRows.Check("!core.mapeditor.mirror.turn.flipy", part.FlipY, on =>
        {
            part.FlipY = on;
            Changed();
        }));
        inPlace = OptionRows.Check("!core.mapeditor.mirror.turn.inplace", part.At is null, on =>
        {
            part.At = on ? null : part.Centre;
            FillTurn();
            Changed();
        });
        box.AddChild(inPlace);
        box.AddChild(Pair("!core.mapeditor.mirror.turn.at", atX, atY));
        return box;
    }

    static HBoxContainer Pair(string text, SpinBox x, SpinBox y)
    {
        var row = new HBoxContainer();
        row.AddChild(new Label { Text = text, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
        row.AddChild(x);
        row.AddChild(y);
        return row;
    }

    void FillTurn()
    {
        if (fromX is null || fromY is null || toX is null || toY is null || atX is null || atY is null || inPlace is null) return;
        Normalise();
        fromX.SetValueNoSignal(part.From.X);
        fromY.SetValueNoSignal(part.From.Y);
        toX.SetValueNoSignal(part.To.X);
        toY.SetValueNoSignal(part.To.Y);
        var at = part.At ?? part.Centre;
        atX.SetValueNoSignal(at.X);
        atY.SetValueNoSignal(at.Y);
        atX.Editable = atY.Editable = part.At is not null;
        inPlace.SetPressedNoSignal(part.At is null);
    }

    // the rectangle with its first cell the smaller one, inside the map
    void Normalise()
    {
        int w = Context.Map.Width - 1, h = Context.Map.Height - 1;
        var a = part.From;
        var b = part.To;
        part.From = new MapPos(Math.Clamp(Math.Min(a.X, b.X), 0, w), Math.Clamp(Math.Min(a.Y, b.Y), 0, h));
        part.To = new MapPos(Math.Clamp(Math.Max(a.X, b.X), 0, w), Math.Clamp(Math.Max(a.Y, b.Y), 0, h));
    }

    // what the original part (or the rectangle) holds, listed under the panel's layers; taken again after an edit
    void ShowSource()
    {
        if (listed is null)
        {
            var world = Context.Session.World;
            var map = Context.Map;
            if (turning)
            {
                if (hasPart)
                {
                    var cells = new List<MapPos>();
                    for (int y = part.From.Y; y <= part.To.Y; y++)
                        for (int x = part.From.X; x <= part.To.X; x++) cells.Add(new MapPos(x, y));
                    listed = MapCopy.CaptureCells(world, part.Centre.SampleVertex, cells);
                }
            }
            else
            {
                var p = Plan;
                var cells = new List<(MapPos, MapPos)>();
                var vertices = new List<(FinePos, FinePos)>();
                for (int y = 0; y < map.Height; y++)
                    for (int x = 0; x < map.Width; x++)
                        if (p.PartOf(new MapPos(x, y)) == p.Original) cells.Add((new MapPos(x, y), new MapPos(x, y)));
                for (int y = 0; y < map.VertexHeight; y++)
                    for (int x = 0; x < map.VertexWidth; x++)
                        if (p.PartOf(new FinePos(x, y)) == p.Original) vertices.Add((new FinePos(x, y), new FinePos(x, y)));
                listed = MapCopy.CapturePairs(world, vertices, cells);
            }
        }
        panel.Show(listed);
    }

    // ── Intents (MapEditorMod.Mirror.cs) ──

    /// <summary>
    /// <c>core.mapeditor.mirror.fair</c>: "Make the map fair" with a symmetry, its fit (an index of <see cref="MirrorFits.Of(MirrorSymmetry, int, int)"/>),
    /// the original part and the copies switched off, as the panel's rows and the map's clicks set them.
    /// </summary>
    public void Fair(MirrorSymmetry chosen, int? fit, int? original, IEnumerable<int> off, MapPos? at = null)
    {
        if (!chosen.IsValid) return;
        turning = false;
        symmetry = chosen;
        centre = at;
        var p = Plan;
        var fits = Fits();
        if (fit is >= 0 && fit < fits.Count) p.Fit = fits[fit.Value];
        if (original is >= 0 && original < p.Parts)
        {
            p.Original = original.Value;
            DefaultNumbers();
        }
        for (int k = 0; k < p.Parts; k++) p.Targets[k] = !off.Contains(k);
        whatChoice?.Select(0);
        ShowBoxes();
        FillFair();
        Changed();
    }

    /// <summary>
    /// <c>core.mapeditor.mirror.turn</c>: "Turn a part over" with the rectangle's cells, the flips and where its centre lands (null:
    /// back where it was), as the panel's rows and the map's drag set them.
    /// </summary>
    public void Turn(MapPos from, MapPos to, bool flipX, bool flipY, MapPos? at)
    {
        turning = true;
        part.From = from;
        part.To = to;
        part.FlipX = flipX;
        part.FlipY = flipY;
        part.At = at;
        hasPart = true;
        whatChoice?.Select(1);
        ShowBoxes();
        FillTurn();
        Changed();
    }

    // ── Apply ────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>
    /// Apply (its button, Enter, a click on the original part, <c>core.mapeditor.mirror.apply</c>): one undo step.
    /// </summary>
    public void Apply()
    {
        var map = Context.Map;
        var edit = Context.Edit;
        List<MirrorCopy> copies;
        if (turning)
        {
            if (!hasPart) return;
            Normalise();
            copies = [part.Make(map.Width, map.Height, map.VertexWidth, map.VertexHeight, edit.StartPositions)];
            PartTurn.KeepOrder(rows, edit.StartPositions.Count);
        }
        else
        {
            var p = Plan;
            var originals = Originals();
            rows.Kept.Clear();
            for (int i = 0; i < originals.Count; i++) rows.Kept[originals[i]] = numbers.GetValueOrDefault((p.Original, i), i + 1);
            copies = p.Make(map.VertexWidth, map.VertexHeight);
            foreach (var c in copies) c.Numbers = originals.Select((_, i) => numbers.GetValueOrDefault((c.Part, i), 0)).ToList();
            var all = rows.Kept.Values.Concat(copies.SelectMany(c => c.Numbers!)).ToList();
            if (all.Distinct().Count() != all.Count)
            {
                Context.Say("!core.mapeditor.mirror.twice");
                return;
            }
            if (copies.Count == 0)
            {
                Context.Say("!core.mapeditor.mirror.nocopy");
                return;
            }
        }
        MirrorReport result = new();
        if (!Stroke("!core.mapeditor.mode.mirror", () =>
        {
            result = MirrorApply.Run(edit, copies, Context.Shaping.Paste, rows, Context.Cliffs);
            // the zones inside the edit, so the step joins it: one Undo
            if (rows.Zones && Context.Session.Environment is { } env)
            {
                var plan = turning ? null : Plan;
                var turn = part.Map;
                MirrorZones.Run(env, Context.Geometry, map.Width, map.Height, copies,
                    (c, x, y) => plan is null ? turn.ApplyPoint(x, y) : plan.TargetOf(c.Part, x, y));
            }
        })) return;
        Context.Shaping.ContinentsStale = true;
        Context.Say(string.Format(Locale.Fetch("!core.mapeditor.mirror.done"), result.Done, result.LeftOut.Count));
        if (report is not null)
            report.Text = string.Join("\n", result.LeftOut.Take(12).Select(l =>
                string.Format(Locale.Fetch(l.Text), l.Cell.X.ToString(CultureInfo.InvariantCulture), l.Cell.Y.ToString(CultureInfo.InvariantCulture))))
                + (result.LeftOut.Count > 12 ? "\n…" : "");
        if (!turning) FillPlayers();
        listed = null;
        ShowSource();
        Changed();
    }

    // ── The map ──────────────────────────────────────────────────────────────────────────────────────────────────────

    public override bool Input(InputEvent e, EditorPoint? at)
    {
        if (e is InputEventKey { Pressed: true, Echo: false, Keycode: Key.Enter or Key.KpEnter })
        {
            Apply();
            return true;
        }
        if (e is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } b) return false;
        return turning ? TurnInput(b, at) : FairInput(b, at);
    }

    bool FairInput(InputEventMouseButton b, EditorPoint? at)
    {
        if (!b.Pressed || at is not { } p) return false;
        var mirror = Plan;
        int k = mirror.PartOf(p.Vertex);
        if (k < 0) return true;
        if (b.ButtonIndex == MouseButton.Right) MakeOriginal(k);
        else if (k == mirror.Original) Apply();
        else
        {
            mirror.Targets[k] = !mirror.Targets[k];
            FillFair();
        }
        Changed();
        return true;
    }

    bool TurnInput(InputEventMouseButton b, EditorPoint? at)
    {
        if (b.ButtonIndex == MouseButton.Right)
        {
            if (!b.Pressed) return true;
            hasPart = false;
            dragFrom = null;
            listed = null;
            ShowSource();
            Changed();
            return true;
        }
        if (b.Pressed)
        {
            if (at is not { } p) return false;
            if (hasPart && part.Contains(p.Cell))
            {
                Apply();
                return true;
            }
            if (hasPart && part.At is not null)
            {
                part.At = p.Cell;
                FillTurn();
                Changed();
                return true;
            }
            dragFrom = p.Cell;
            part.From = part.To = p.Cell;
            hasPart = true;
            Changed();
            return true;
        }
        if (dragFrom is null) return false;
        if (at is { } q) part.To = q.Cell;
        dragFrom = null;
        FillTurn();
        listed = null;
        ShowSource();
        Changed();
        return true;
    }

    public override void Process(double delta, EditorPoint? at)
    {
        if (dragFrom is { } from && at is { } p && p.Cell != part.To)
        {
            part.From = from;
            part.To = p.Cell;
            drawStale = true;
        }
        base.Process(delta, at);
        if (drawStale) Draw();
    }

    protected override MeshInstance3D? MakeCursor(EditorPoint at) =>
        GroundMarks.CellHexagons(Context, [(at.Cell, Source with { A = GroundMarks.InsideAlpha })], onTop: true);

    // the parts (or the rectangle and its landing) on the map and on the minimap, with the start positions the copies make
    void Draw()
    {
        drawStale = false;
        drawing?.QueueFree();
        drawing = new Node3D { Name = "Mirror" };
        var mesh = new ImmediateMesh();
        var outline = new List<(Vector3, Vector3)>();
        var minimap = new List<(Vector2[], Color)>();
        mesh.SurfaceBegin(Mesh.PrimitiveType.Triangles, GroundMarks.Material(onTop: true));
        int added = 0;
        if (turning)
        {
            if (hasPart)
            {
                var (sx0, sy0, sx1, sy1) = Box(part.From, part.To);
                added += Quad(mesh, sx0, sy0, sx1, sy1, Source with { A = GroundMarks.InsideAlpha }, outline, minimap);
                if (part.At is not null || part.FlipX || part.FlipY)
                {
                    var m = part.Map;
                    var (a, bb) = (m.Apply(part.From), m.Apply(part.To));
                    var (tx0, ty0, tx1, ty1) = Box(new MapPos(Math.Min(a.X, bb.X), Math.Min(a.Y, bb.Y)), new MapPos(Math.Max(a.X, bb.X), Math.Max(a.Y, bb.Y)));
                    if (part.At is not null) added += Quad(mesh, tx0, ty0, tx1, ty1, Target with { A = GroundMarks.InsideAlpha }, outline, minimap);
                }
            }
        }
        else
        {
            var p = Plan;
            for (int k = 0; k < p.Parts; k++)
            {
                var colour = k == p.Original ? Source with { A = GroundMarks.InsideAlpha }
                    : p.Targets[k] ? Target with { A = GroundMarks.InsideAlpha } : Target with { A = Faint };
                added += Polygon(mesh, p.Outline(k), colour, k == p.Original ? outline : null, minimap);
            }
        }
        if (added == 0)
            for (int i = 0; i < 3; i++) mesh.SurfaceAddVertex(Vector3.Zero);
        mesh.SurfaceEnd();
        if (outline.Count > 0)
        {
            mesh.SurfaceBegin(Mesh.PrimitiveType.Lines, GroundMarks.Material(onTop: true));
            foreach (var (a, b) in outline)
            {
                mesh.SurfaceSetColor(Source);
                mesh.SurfaceAddVertex(a);
                mesh.SurfaceSetColor(Source);
                mesh.SurfaceAddVertex(b);
            }
            mesh.SurfaceEnd();
        }
        drawing.AddChild(new MeshInstance3D { Mesh = mesh, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off });
        if (rows.Starts) DrawStarts(drawing);
        Context.Marks.AddChild(drawing);
        Context.MinimapMarks.Set(minimap);
    }

    // the start positions the Apply makes, in blue with their numbers
    void DrawStarts(Node3D node)
    {
        var starts = Context.Edit.StartPositions;
        var marks = new List<(MapPos Cell, string Number)>();
        if (turning)
        {
            if (!hasPart || part.At is null && !part.FlipX && !part.FlipY) return;
            var m = part.Map;
            for (int i = 0; i < starts.Count; i++)
                if (part.Contains(starts[i])) marks.Add((m.Apply(starts[i]), part.At is null ? $"{i + 1}" : "+"));
        }
        else
        {
            var p = Plan;
            var originals = Originals();
            foreach (int k in p.Copies)
                for (int i = 0; i < originals.Count; i++)
                    marks.Add((p.TargetOf(k, starts[originals[i]]), numbers.GetValueOrDefault((k, i), 0).ToString(CultureInfo.InvariantCulture)));
        }
        marks.RemoveAll(m => !Context.Map.InMap(m.Cell));
        if (marks.Count == 0) return;
        node.AddChild(GroundMarks.CellHexagons(Context, marks.Select(m => (m.Cell, Target with { A = 0.6f })), onTop: true));
        foreach (var (cell, number) in marks)
            node.AddChild(new Label3D
            {
                Text = number,
                Position = GroundMarks.At(Context, cell.SampleVertex) + new Vector3(0, Context.Geometry.StepX * 3, 0),
                Modulate = Target, OutlineModulate = Colors.Black, FontSize = 96, OutlineSize = 18,
                PixelSize = Context.Geometry.StepX * 0.02f, Billboard = BaseMaterial3D.BillboardModeEnum.Enabled, NoDepthTest = true,
                AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            });
    }

    // a rectangle of cells as a box in half columns, from the first cell's sample vertex to the last cell's far corner
    static (double, double, double, double) Box(MapPos from, MapPos to)
    {
        var (x0, y0) = LatticeMap.Half(from);
        var (x1, y1) = LatticeMap.Half(to);
        return (Math.Min(x0, x1) - 4, Math.Min(y0, y1) - 2, Math.Max(x0, x1) + 4, Math.Max(y0, y1) + 2);
    }

    // a box in half columns as a surface on the ground and the water, through the hills, with its outline (when a list is given) and
    // its corners for the minimap; returns how many triangles it added
    int Quad(ImmediateMesh mesh, double x0, double y0, double x1, double y1, Color colour, List<(Vector3, Vector3)>? outline,
        List<(Vector2[], Color)> minimap)
    {
        var g = Context.Geometry;
        var o = g.Vertex(0, 0);
        Vector3 At(double x, double y)
        {
            float gx = o.X + (float)(x / 2 * g.StepX), gz = o.Z - (float)(y * g.StepZ);
            return new Vector3(gx, MathF.Max(g.HeightAt(gx, gz), g.WaterY) + GroundMarks.Lift, gz);
        }
        int nx = Math.Clamp((int)Math.Ceiling((x1 - x0) / 16), 1, 48), ny = Math.Clamp((int)Math.Ceiling((y1 - y0) / 8), 1, 48);
        var grid = new Vector3[nx + 1, ny + 1];
        for (int j = 0; j <= ny; j++)
            for (int i = 0; i <= nx; i++) grid[i, j] = At(x0 + (x1 - x0) * i / nx, y0 + (y1 - y0) * j / ny);
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
                foreach (var v in new[] { grid[i, j], grid[i + 1, j], grid[i + 1, j + 1], grid[i, j], grid[i + 1, j + 1], grid[i, j + 1] })
                {
                    mesh.SurfaceSetColor(colour);
                    mesh.SurfaceAddVertex(v);
                }
        if (outline is not null)
        {
            for (int i = 0; i < nx; i++)
            {
                outline.Add((grid[i, 0], grid[i + 1, 0]));
                outline.Add((grid[i, ny], grid[i + 1, ny]));
            }
            for (int j = 0; j < ny; j++)
            {
                outline.Add((grid[0, j], grid[0, j + 1]));
                outline.Add((grid[nx, j], grid[nx, j + 1]));
            }
        }
        Vector2 Flat(double x, double y) => new(o.X + (float)(x / 2 * g.StepX), o.Z - (float)(y * g.StepZ));
        minimap.Add(([Flat(x0, y0), Flat(x1, y0), Flat(x1, y1), Flat(x0, y1)], colour with { A = Math.Max(colour.A, 0.12f) }));
        return 2 * nx * ny;
    }

    // a convex polygon in half columns on the ground (a part's outline): its fan's triangles cut into a grid that follows the
    // terrain, as Quad's rectangle
    int Polygon(ImmediateMesh mesh, IReadOnlyList<(double X, double Y)> points, Color colour, List<(Vector3, Vector3)>? outline,
        List<(Vector2[], Color)> minimap)
    {
        if (points.Count < 3) return 0;
        var g = Context.Geometry;
        var o = g.Vertex(0, 0);
        Vector3 At(double x, double y)
        {
            float gx = o.X + (float)(x / 2 * g.StepX), gz = o.Z - (float)(y * g.StepZ);
            return new Vector3(gx, MathF.Max(g.HeightAt(gx, gz), g.WaterY) + GroundMarks.Lift, gz);
        }
        static int Steps((double X, double Y) a, (double X, double Y) b) =>
            Math.Clamp((int)Math.Ceiling(Math.Max(Math.Abs(b.X - a.X) / 16, Math.Abs(b.Y - a.Y) / 8)), 1, 48);
        int n = 1;
        for (int i = 0; i < points.Count; i++) n = Math.Max(n, Steps(points[i], points[(i + 1) % points.Count]));
        int added = 0;
        var a = points[0];
        var grid = new Vector3[n + 1, n + 1];
        for (int t = 1; t + 1 < points.Count; t++)
        {
            var (b, c) = (points[t], points[t + 1]);
            for (int j = 0; j <= n; j++)
                for (int i = 0; i + j <= n; i++)
                    grid[i, j] = At(a.X + ((b.X - a.X) * i + (c.X - a.X) * j) / n, a.Y + ((b.Y - a.Y) * i + (c.Y - a.Y) * j) / n);
            void Triangle(Vector3 p0, Vector3 p1, Vector3 p2)
            {
                foreach (var v in new[] { p0, p1, p2 })
                {
                    mesh.SurfaceSetColor(colour);
                    mesh.SurfaceAddVertex(v);
                }
                added++;
            }
            for (int j = 0; j < n; j++)
                for (int i = 0; i + j < n; i++)
                {
                    Triangle(grid[i, j], grid[i + 1, j], grid[i, j + 1]);
                    if (i + j + 1 < n) Triangle(grid[i + 1, j], grid[i + 1, j + 1], grid[i, j + 1]);
                }
        }
        if (outline is not null)
            for (int i = 0; i < points.Count; i++)
            {
                var (p0, p1) = (points[i], points[(i + 1) % points.Count]);
                int m = Steps(p0, p1);
                for (int e = 0; e < m; e++)
                    outline.Add((At(p0.X + (p1.X - p0.X) * e / m, p0.Y + (p1.Y - p0.Y) * e / m),
                        At(p0.X + (p1.X - p0.X) * (e + 1) / m, p0.Y + (p1.Y - p0.Y) * (e + 1) / m)));
            }
        Vector2 Flat(double x, double y) => new(o.X + (float)(x / 2 * g.StepX), o.Z - (float)(y * g.StepZ));
        minimap.Add((points.Select(q => Flat(q.X, q.Y)).ToArray(), colour with { A = Math.Max(colour.A, 0.12f) }));
        return added;
    }

    public override void Dispose()
    {
        Context.MapEdited -= OnMapEdited;
        drawing?.QueueFree();
        drawing = null;
        Context.MinimapMarks.Set([]);
        base.Dispose();
    }
}
