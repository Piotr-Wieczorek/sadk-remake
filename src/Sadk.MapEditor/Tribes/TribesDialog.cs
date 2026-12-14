using System.Globalization;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.Game.Rendering.Panels;
using Core.Game.Rendering.Selection;
using Core.MapEditor.Dialogs;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Text;
using Sadk.Presentation.Ui;

namespace Core.MapEditor;

/// <summary>
/// Edit, Sacrifices and starting goods (<c>core.mapeditor.tribes</c>, docs/remake/map-editor.md §3.8): for each tribe the
/// sacrifices its temples offer on the map and the goods its headquarters starts with (<see cref="TribeSetup"/>). The remake's
/// own (the maintainer's tester, 2026-12-12): the original's editor has neither; its maps got both from the tribes' lists when
/// they were made. Every change is one undo step at once through set-up mode (<see cref="MapEditing.SetSacrifices"/>,
/// <see cref="MapEditing.SetInitialGoods"/>), the changes of one amount shortly after each other a single one; both are saved in
/// the map in both formats. The presets row keeps the sacrifices of every tribe at once (<see cref="SacrificePresets"/>, kind
/// <c>sacrifices</c>; core.mapeditor ships DnG-AdK-Mapedit's five); a preset loaded is one undo step.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class TribesDialog(EditorContext c) : EditDialog(c, "!core.mapeditor.tribes.title")
{
    public const string DialogId = "core.mapeditor.tribes";

    /// <summary>
    /// How long after a change of an amount the next change of the same one still joins its step, in milliseconds.
    /// </summary>
    public const ulong MergeWindow = 1500;

    /// <summary>The most of a good the field takes.</summary>
    public const int MostGoods = 9999;

    readonly List<(RegistryEntry Entry, CheckBox Box)> sacrificeBoxes = new();
    readonly List<(RegistryEntry Entry, SpinBox Box)> goodBoxes = new();
    IReadOnlyList<RegistryEntry> tribes = [];
    OptionButton? choice;
    VBoxContainer? sacrificeList;
    GridContainer? goodList;
    Label? shown;
    IconConfig? icons;
    int shownTribe = -1;
    bool filling;
    (int Tribe, int Good, EditRecord Record, ulong At)? last;

    protected override bool AppliesAsEdit => false;
    protected override bool HasWhere => false;
    protected override bool CanCollect => false;
    protected override bool HasApply => false;
    protected override string? PresetKind => SacrificePresets.Kind;
    protected override Vector2I Size => new(680, 680);

    protected override string? Apply(EditScope where) => null;

    RegistryEntry? Tribe => choice is { Selected: >= 0 } c && c.Selected < tribes.Count ? tribes[c.Selected] : null;

    protected override Control BuildContent()
    {
        icons = IconConfig.Read(Context.Render.Document(UiLayout.IconConfigFile));
        tribes = TribeSetup.Tribes(Context.Registry);
        // the tribe of the map's first player at first
        int first = tribes.ToList().FindIndex(t => t.Id == Context.Edit.PlayerSlots[0].Tribe);
        choice = DialogRows.Choice(tribes.Select(t => "!" + t.As<TribeDef>().Name), Math.Max(first, 0), _ => Fill());
        var box = new VBoxContainer();
        box.AddChild(DialogRows.Grid(("!core.mapeditor.tribes.tribe", choice)));
        var tabs = new TabContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        box.AddChild(tabs);

        var sacrifices = new VBoxContainer();
        sacrifices.AddChild(Text("!core.mapeditor.tribes.sacrifices.about"));
        sacrifices.AddChild(Buttons(
            ("!core.mapeditor.tribes.defaults", () => SetSacrifices(TribeSetup.DefaultSacrifices)),
            ("!core.mapeditor.tribes.all", () => SetSacrifices(t => TribeSetup.Sacrifices(Context.Registry, t, Context.Edit.SacrificesOf(t.Id)).Select(e => e.Id).ToList())),
            ("!core.mapeditor.tribes.none", () => SetSacrifices(_ => []))));
        shown = Text("");
        sacrifices.AddChild(shown);
        sacrificeList = new VBoxContainer();
        sacrifices.AddChild(sacrificeList);
        tabs.AddChild(sacrifices);
        tabs.SetTabTitle(0, Locale.Fetch("!core.mapeditor.tribes.sacrifices"));

        var goods = new VBoxContainer();
        goods.AddChild(Text("!core.mapeditor.tribes.goods.about"));
        goods.AddChild(Buttons(("!core.mapeditor.tribes.defaults", () =>
        {
            if (Tribe is { } t) Change("!core.mapeditor.tribes.goods.step", e => e.SetInitialGoods(t.Id, Context.TribeSetup.DefaultGoods(Context.Registry, t)));
        })));
        goodList = new GridContainer { Columns = 6 };
        goods.AddChild(goodList);
        tabs.AddChild(goods);
        tabs.SetTabTitle(1, Locale.Fetch("!core.mapeditor.tribes.goods"));

        Context.Session.History.Changed += Fill;
        Fill();
        return box;
    }

    protected override void OnClosing() => Context.Session.History.Changed -= Fill;

    static Label Text(string text) => new()
    {
        Text = text.Length > 0 ? Locale.Fetch(text) : "", AutowrapMode = TextServer.AutowrapMode.WordSmart, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
    };

    static HBoxContainer Buttons(params (string Text, Action Do)[] buttons)
    {
        var row = new HBoxContainer();
        foreach (var (text, act) in buttons)
        {
            var b = new Button { Text = Locale.Fetch(text), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
            b.Pressed += act;
            row.AddChild(b);
        }
        return row;
    }

    // ── Changes ──────────────────────────────────────────────────────────────────────────────────────────────────────

    // a change as one undo step; nothing while the editor has an edit open
    EditRecord? Change(string name, Func<MapEditing, bool> change)
    {
        if (Context.Edit.Open is not null)
        {
            Say("!core.mapeditor.file.editopen");
            Fill();
            return null;
        }
        Context.BeginEdit(name);
        change(Context.Edit);
        return Context.EndEdit();
    }

    void SetSacrifices(Func<RegistryEntry, List<int>> list)
    {
        if (Tribe is { } t) Change("!core.mapeditor.tribes.sacrifices.step", e => e.SetSacrifices(t.Id, list(t)));
    }

    void Take(RegistryEntry sacrifice, bool on) => SetSacrifices(t =>
    {
        var list = Context.Edit.SacrificesOf(t.Id).Where(id => id != sacrifice.Id).ToList();
        if (on) list.Add(sacrifice.Id);
        return list;
    });

    void SetAmount(RegistryEntry good, int amount)
    {
        if (Tribe is not { } t) return;
        ulong now = Time.GetTicksMsec();
        // the same amount changed again right away (a field's arrow held down): the step made anew from before the first change
        if (last is { } l && l.Tribe == t.Id && l.Good == good.Id && now - l.At <= MergeWindow && Context.Edit.Open is null
            && ReferenceEquals(Context.Session.History.Newest?.Record, l.Record))
        {
            filling = true;
            try { Context.Undo(); }
            finally { filling = false; }
        }
        var record = Change("!core.mapeditor.tribes.goods.step", e => e.SetInitialGoods(t.Id, TribeSetup.With(e.InitialGoodsOf(t.Id), good.Id, amount)));
        last = record is { IsEmpty: false } ? (t.Id, good.Id, record, now) : null;
    }

    // ── Presets: every tribe's sacrifices ────────────────────────────────────────────────────────────────────────────

    protected override XElement? SavePreset() =>
        SacrificePresets.Write(Context.Registry, tribes.Select(t => (t, Context.Edit.SacrificesOf(t.Id))));

    protected override void LoadPreset(XElement body) =>
        Change("!core.mapeditor.tribes.sacrifices.step", e => SacrificePresets.Apply(e, Context.Registry, body, m => GD.PushWarning(m)));

    // ── What is shown ────────────────────────────────────────────────────────────────────────────────────────────────

    AtlasTexture? Picture(UiPicture? p) => p is not null && Context.Render.Texture(p.Texture) is { } atlas ? UiBuilder.Atlas(atlas, p.Region) : null;

    static string NameOf(RegistryEntry e) => e.Definition switch
    {
        SacrificeDef { Name.Length: > 0 } s => Locale.Fetch(s.Name),
        GoodDef { Name.Length: > 0 } g => Locale.Fetch(g.Name),
        _ => e.Key,
    };

    static string Costs(SacrificeDef d) => string.Join(", ", d.Costs.Where(g => g.Good?.Entry is not null)
        .Select(g => string.Create(CultureInfo.InvariantCulture, $"{g.Amount} × {NameOf(g.Good!.Entry!)}")));

    void Fill()
    {
        if (filling || Tribe is not { } t || sacrificeList is null || goodList is null || shown is null || icons is null) return;
        filling = true;
        try
        {
            var chosen = Context.Edit.SacrificesOf(t.Id);
            var goods = Context.Edit.InitialGoodsOf(t.Id);
            var offered = TribeSetup.Sacrifices(Context.Registry, t, chosen);
            var givable = Context.TribeSetup.Goods(Context.Registry, t, goods.Select(g => g.Good));
            // the rows are made anew for another tribe or when the map's list brings one the tribe has not, else only set
            if (shownTribe != t.Id || !offered.SequenceEqual(sacrificeBoxes.Select(b => b.Entry)) || !givable.SequenceEqual(goodBoxes.Select(b => b.Entry)))
                MakeRows(t, offered, givable);
            foreach (var (e, box) in sacrificeBoxes) box.SetPressedNoSignal(chosen.Contains(e.Id));
            foreach (var (e, box) in goodBoxes) box.SetValueNoSignal(goods.FirstOrDefault(g => g.Good == e.Id).Amount);
            var (atOnce, researched) = TribeSetup.Rows(Context.Registry, chosen);
            shown.Text = string.Format(Locale.Fetch("!core.mapeditor.tribes.sacrifices.count"), chosen.Count)
                + (atOnce > TribeSetup.ShownPerRow || researched > TribeSetup.ShownPerRow
                    ? "\n" + string.Format(Locale.Fetch("!core.mapeditor.tribes.sacrifices.toomany"), TribeSetup.ShownPerRow, atOnce, researched) : "");
        }
        finally { filling = false; }
    }

    void MakeRows(RegistryEntry tribe, IReadOnlyList<RegistryEntry> offered, IReadOnlyList<RegistryEntry> givable)
    {
        shownTribe = tribe.Id;
        sacrificeBoxes.Clear();
        goodBoxes.Clear();
        foreach (var n in sacrificeList!.GetChildren()) n.QueueFree();
        foreach (var n in goodList!.GetChildren()) n.QueueFree();
        foreach (bool research in new[] { false, true })
        {
            var row = offered.Where(e => e.As<SacrificeDef>().ResearchDuration > 0 == research).ToList();
            if (row.Count == 0) continue;
            sacrificeList.AddChild(Text(research ? "!core.mapeditor.tribes.sacrifices.research" : "!core.mapeditor.tribes.sacrifices.atonce"));
            foreach (var e in row)
            {
                var def = e.As<SacrificeDef>();
                var line = new HBoxContainer();
                string costs = Costs(def), tip = $"{costs}\n{Locale.Fetch(SacrificeTipRules.DescriptionKey(def.Name))}";
                var box = new CheckBox
                {
                    Text = NameOf(e), Icon = Picture(SacrificeIcons.Of(def, icons!.Goods)), ExpandIcon = false, TooltipText = tip,
                    SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, ClipText = true, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
                };
                box.AddThemeConstantOverride("icon_max_width", 28);
                box.Toggled += on => { if (!filling) Take(e, on); };
                line.AddChild(box);
                line.AddChild(new Label
                {
                    Text = costs, TooltipText = tip, MouseFilter = Control.MouseFilterEnum.Pass, CustomMinimumSize = new Vector2(290, 0),
                    ClipText = true, TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
                });
                sacrificeList.AddChild(line);
                sacrificeBoxes.Add((e, box));
            }
        }
        // the boxes in the order offered, as Fill compares them
        var order = offered.Select((e, i) => (e.Id, i)).ToDictionary(x => x.Id, x => x.i);
        sacrificeBoxes.Sort((a, b) => order[a.Entry.Id].CompareTo(order[b.Entry.Id]));
        // two goods of one name (the ox as a ware and as a carrier) say which is which
        var twice = givable.GroupBy(NameOf).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var e in givable)
        {
            goodList.AddChild(new TextureRect
            {
                Texture = Picture(icons!.Goods.Of(e.As<GoodDef>().Name)), CustomMinimumSize = new Vector2(28, 28),
                ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
            });
            goodList.AddChild(new Label
            {
                Text = twice.Contains(NameOf(e)) ? $"{NameOf(e)} ({e.Key})" : NameOf(e), TooltipText = e.Key, MouseFilter = Control.MouseFilterEnum.Pass, ClipText = true,
                SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled,
            });
            var amount = DialogRows.Number(0, MostGoods, 1, 0, v => { if (!filling) SetAmount(e, (int)v); });
            goodList.AddChild(amount);
            goodBoxes.Add((e, amount));
        }
    }
}
