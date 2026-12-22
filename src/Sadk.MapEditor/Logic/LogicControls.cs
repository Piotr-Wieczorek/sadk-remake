using System.Globalization;
using Core.Game.Editing;
using Godot;
using Sadk.Engine;
using Sadk.Engine.Simulation;
using Sadk.Engine.Text;

namespace Core.MapEditor.Logic;

/// <summary>
/// What the logical editor's and Swap objects' dialogs share of an open editor (docs/remake/map-editor.md §3.6, §3.7): the
/// registered parts as a catalog, and the copy of the world Collect runs on, so Collect shows exactly what Apply would change
/// without touching the edited map (no id taken, nothing announced): the map as Save would write it (<see cref="EditorContext.Snapshot"/>)
/// built into a world of its own, kept until the map is edited, each Collect undone on it. While a dialog that collects is open
/// the copy is built again on a worker after every edit (<see cref="Follow"/>), so Collect finds it ready.
/// </summary>
[ModApi(Since = "0.3")]
public static class LogicEditor
{
    static readonly System.Runtime.CompilerServices.ConditionalWeakTable<EditorContext, Scratch> scratch = new();

    // the copy of one version of the map, built or being built on a worker
    sealed class Scratch(int version, Task<MapEditing> edit)
    {
        public int Version { get; } = version;
        public Task<MapEditing> Edit { get; } = edit;
    }

    /// <summary>
    /// The registered conditions, operations and object kinds, over the editor's registry and ground resources.
    /// </summary>
    public static LogicCatalog Catalog(EditorContext c) => LogicCatalog.Registered(c.Registry, c.ObjectData.Resources);

    /// <summary>
    /// Runs <paramref name="collect"/> on a copy of the edited world inside an edit that is undone afterwards; its result. A copy
    /// still being built for this version of the map is waited for; without one it is built now.
    /// </summary>
    public static T OnCopy<T>(EditorContext c, Func<MapEditing, T> collect)
    {
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        var edit = Prepare(c).Edit.GetAwaiter().GetResult();
        var waited = System.Diagnostics.Stopwatch.GetElapsedTime(start);
        edit.Begin("collect");
        try { return collect(edit); }
        finally
        {
            var record = edit.End();
            edit.Undo(record);
            edit.World.TakeEvents();
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"core.mapeditor.logic: Collect waited {waited.TotalMilliseconds:0.#} ms for its copy and ran in {(System.Diagnostics.Stopwatch.GetElapsedTime(start) - waited).TotalMilliseconds:0.#} ms"));
        }
    }

    /// <summary>
    /// Keeps the copy of the edited world for Collect ready while a dialog that collects is open: its build is started now and
    /// after every edit, on a worker; the main thread only exports the map (<see cref="EditorContext.Snapshot"/>, which the
    /// overlays read too). A build overtaken by a later edit runs to its end and is dropped. Disposing stops following.
    /// </summary>
    internal static IDisposable Follow(EditorContext c)
    {
        if (c.Mod.Simulation is null) return new Following(c, null);
        void Edited(Sadk.Engine.Simulation.GridRect _) => Prepare(c);
        Prepare(c);
        c.MapEdited += Edited;
        return new Following(c, Edited);
    }

    sealed class Following(EditorContext c, Action<Sadk.Engine.Simulation.GridRect>? edited) : IDisposable
    {
        public void Dispose()
        {
            if (edited is not null) c.MapEdited -= edited;
        }
    }

    // the copy of the map's current version: the kept one, or one started on a worker from the map as Save would write it
    static Scratch Prepare(EditorContext c)
    {
        if (scratch.TryGetValue(c, out var s) && s.Version == c.SnapshotVersion) return s;
        if (c.Mod.Simulation is not { } catalog) throw new InvalidOperationException("the mod set has no simulation");
        var loaded = new LoadedMap(c.Session.Loaded.Ref, c.Snapshot, false);
        var old = s;
        s = new Scratch(c.SnapshotVersion, BuildCopy(catalog, c.Registry, loaded, c.Edit.CanTurn));
        scratch.AddOrUpdate(c, s);
        if (old is not null) Drop(old);
        return s;
    }

    /// <summary>
    /// The editor closes: its copy for Collect is dropped (<see cref="EditorWorldDrops"/>).
    /// </summary>
    internal static void ForgetCopy(EditorContext c)
    {
        if (scratch.TryGetValue(c, out var s) && scratch.Remove(c)) Drop(s);
    }

    // a copy overtaken by an edit or left by the editor: its world dropped once it is built (docs/remake/mod-api.md M4); no one
    // reads it any more, so the drop may run on the worker that built it
    static void Drop(Scratch s) =>
        s.Edit.ContinueWith(static t => EditorWorldDrops.Drop(t.Result.World), CancellationToken.None,
            TaskContinuationOptions.OnlyOnRanToCompletion | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);

    /// <summary>
    /// A world of an edited map's export (<see cref="EditorWorlds.Build"/>) with its edit tracker, built on a worker: the build
    /// reads only the export, the mod set's simulation and its registry, which no one writes while the editor is open.
    /// </summary>
    internal static Task<MapEditing> BuildCopy(SimulationCatalog catalog, Sadk.Engine.Registry.Registry registry, LoadedMap map, bool canTurn) =>
        Task.Run(() =>
        {
            long start = System.Diagnostics.Stopwatch.GetTimestamp();
            var edit = new MapEditing(EditorWorlds.Build(catalog, registry, map)) { CanTurn = canTurn };
            GD.Print(string.Create(CultureInfo.InvariantCulture,
                $"core.mapeditor.logic: Collect's copy of the map built in {System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalMilliseconds:0.#} ms on a worker"));
            return edit;
        });

    /// <summary>
    /// A colour of <c>#rrggbb</c> (orange when it is none), drawn half transparent.
    /// </summary>
    public static Color ColourOf(string hex, float alpha = 0.55f) =>
        (Color.HtmlIsValid(hex) ? Color.FromHtml(hex) : Colors.Orange) with { A = alpha };

    /// <summary>
    /// A text key fetched, plain text as it is.
    /// </summary>
    public static string Text(string text) => text.StartsWith('!') ? Locale.Fetch(text) : text;
}

/// <summary>
/// The editor of one step of a rule (docs/remake/map-editor.md §3.7): its type chosen from the registered ones of the grid, Not for a
/// condition, the type's parameters as rows (<see cref="LogicParam"/>: a number, a choice, a list of entries, a flag), a nested
/// condition for a type that asks one of other places (Neighbours), and a button that takes the step away. A mod's condition gets
/// its rows from its parameters, without dialog code of its own.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class StepEditor
{
    readonly VBoxContainer box = new();
    readonly LogicCatalog catalog;
    readonly LogicStep step;
    readonly bool condition;
    readonly LogicGrid grid;
    readonly Action changed;
    readonly Action? remove;
    readonly GridContainer rows = new() { Columns = 2 };
    readonly VBoxContainer nested = new();

    /// <param name="catalog">the registered parts</param>
    /// <param name="step">the step it edits (changed in place)</param>
    /// <param name="condition">a condition (else an operation)</param>
    /// <param name="grid">the rules' grid: only the types of it are offered</param>
    /// <param name="changed">called after every change</param>
    /// <param name="remove">the remove button's action, or null for none</param>
    public StepEditor(LogicCatalog catalog, LogicStep step, bool condition, LogicGrid grid, Action changed, Action? remove)
    {
        this.catalog = catalog;
        this.step = step;
        this.condition = condition;
        this.grid = grid;
        this.changed = changed;
        this.remove = remove;
        var head = new HBoxContainer();
        box.AddChild(head);
        var types = condition
            ? catalog.Conditions.Where(t => t.Grid is null || t.Grid == grid).Select(t => (t.Id, t.Text)).ToList()
            : catalog.Operations.Where(t => t.Grid is null || t.Grid == grid).Select(t => (t.Id, t.Text)).ToList();
        if (!types.Exists(t => t.Id == step.Type)) types.Add((step.Type, step.Type));
        var type = new OptionButton { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
        foreach (var (id, text) in types) type.AddItem(LogicEditor.Text(text));
        type.Select(types.FindIndex(t => t.Id == step.Type));
        type.ItemSelected += i =>
        {
            step.Type = types[(int)i].Id;
            step.Args.Clear();
            step.Child = null;
            FillDefaults();
            BuildRows();
            changed();
        };
        head.AddChild(type);
        if (condition)
        {
            var not = new CheckBox { Text = Locale.Fetch("!core.mapeditor.logic.not"), ButtonPressed = step.Negate, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
            not.Toggled += on =>
            {
                step.Negate = on;
                changed();
            };
            head.AddChild(not);
        }
        if (remove is not null)
        {
            var x = new Button { Text = "✕", TooltipText = Locale.Fetch("!core.mapeditor.logic.removestep"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled };
            x.Pressed += remove;
            head.AddChild(x);
        }
        var indent = new MarginContainer();
        indent.AddThemeConstantOverride("margin_left", 16);
        var inner = new VBoxContainer();
        inner.AddChild(rows);
        inner.AddChild(nested);
        indent.AddChild(inner);
        box.AddChild(indent);
        FillDefaults();
        BuildRows();
    }

    /// <summary>
    /// The editor's control.
    /// </summary>
    public Control Control => box;

    IReadOnlyList<LogicParam> Params =>
        (condition ? catalog.Condition(step.Type)?.Params : catalog.Operation(step.Type)?.Params) ?? [];

    // a new step (or a new type) starts from its parameters' defaults
    void FillDefaults()
    {
        foreach (var p in Params)
            if (!step.Args.ContainsKey(p.Name) && p.Default.Length > 0) step.Args[p.Name] = p.Default;
        if (condition && catalog.Condition(step.Type) is { HasChild: true } && step.Child is null)
            step.Child = new LogicStep(LogicBase.Prefix + "gridstate").Set("flag", "water");
    }

    void BuildRows()
    {
        foreach (var n in rows.GetChildren()) n.Free();
        foreach (var n in nested.GetChildren()) n.Free();
        foreach (var p in Params) DialogsRow(p);
        if (condition && catalog.Condition(step.Type) is { HasChild: true } && step.Child is { } child)
        {
            nested.AddChild(new Label { Text = Locale.Fetch("!core.mapeditor.logic.child"), AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled });
            nested.AddChild(new StepEditor(catalog, child, true, grid, changed, null).Control);
        }
    }

    void DialogsRow(LogicParam p) =>
        Dialogs.DialogRows.Row(rows, p.Text, LogicParamKinds.Of(p.Kind).Row(new LogicRow(p, step, catalog, changed)));
}

/// <summary>
/// The rows of core.mapeditor's logic parameter kinds (<see cref="LogicParamKind"/>), each bound to its step's argument.
/// </summary>
public static class LogicRows
{

    /// <summary>The row of a <see cref="LogicParamKind.Number"/>: a spin box over the parameter's range.</summary>
    public static Control Number(LogicRow r)
    {
        var (p, step, catalog, changed) = (r.Param, r.Step, r.Catalog, r.Changed);
        double value = double.TryParse(step.Get(p.Name, p.Default), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;
        return Dialogs.DialogRows.Number(p.Min, p.Max, p.Step, value, x =>
        {
            step.Set(p.Name, x);
            changed();
        });
    }

    /// <summary>The row of a <see cref="LogicParamKind.Choice"/>: a list of the options.</summary>
    public static Control Choice(LogicRow r)
    {
        var (p, step, catalog, changed) = (r.Param, r.Step, r.Catalog, r.Changed);
        var options = p.Options?.Invoke(catalog).ToList() ?? [];
        var now = step.Get(p.Name, p.Default);
        return Dialogs.DialogRows.Choice(options.Select(o => o.Text), options.FindIndex(o => o.Value == now), i =>
        {
            step.Set(p.Name, options[i].Value);
            changed();
        });
    }

    /// <summary>The row of a <see cref="LogicParamKind.Flag"/>: a check box.</summary>
    public static Control Flag(LogicRow r)
    {
        var (p, step, catalog, changed) = (r.Param, r.Step, r.Catalog, r.Changed);
        var box = new CheckBox { ButtonPressed = step.Bool(p.Name, p.Default == "true") };
        box.Toggled += on =>
        {
            step.Set(p.Name, on);
            changed();
        };
        return box;
    }

    /// <summary>
    /// The row of a <see cref="LogicParamKind.Entries"/>: a menu of check items, grouped by kind; the button says what is chosen.
    /// </summary>
    public static Control Entries(LogicRow r)
    {
        var (p, step, catalog, changed) = (r.Param, r.Step, r.Catalog, r.Changed);
        var options = p.Options?.Invoke(catalog).ToList() ?? [];
        var chosen = step.List(p.Name).ToHashSet();
        var button = new MenuButton { Flat = false, AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled, ClipText = true };
        var menu = button.GetPopup();
        menu.HideOnCheckableItemSelection = false;
        menu.AutoTranslateMode = Node.AutoTranslateModeEnum.Disabled;
        string group = "";
        foreach (var o in options)
        {
            if (o.Group != group && o.Group.Length > 0 && o.Value.Contains(':'))
            {
                group = o.Group;
                menu.AddSeparator(LogicEditor.Text(group));
            }
            int i = menu.ItemCount;
            menu.AddCheckItem(LogicEditor.Text(o.Text));
            menu.SetItemMetadata(i, o.Value);
            menu.SetItemChecked(i, chosen.Contains(o.Value));
        }
        void Show()
        {
            var names = options.Where(o => chosen.Contains(o.Value)).Select(o => LogicEditor.Text(o.Text)).ToList();
            button.Text = names.Count == 0 ? Locale.Fetch("!core.mapeditor.logic.nonechosen")
                : names.Count <= 3 ? string.Join(", ", names) : string.Format(Locale.Fetch("!core.mapeditor.logic.chosen"), names.Count);
        }
        menu.IndexPressed += i =>
        {
            int at = (int)i;
            if (menu.IsItemSeparator(at)) return;
            var value = menu.GetItemMetadata(at).AsString();
            bool on = !menu.IsItemChecked(at);
            menu.SetItemChecked(at, on);
            if (on) chosen.Add(value);
            else chosen.Remove(value);
            step.Set(p.Name, options.Where(o => chosen.Contains(o.Value)).Select(o => o.Value));
            Show();
            changed();
        };
        Show();
        return button;
    }
}
