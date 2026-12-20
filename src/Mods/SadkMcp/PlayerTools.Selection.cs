using System.Reflection;
using System.Text.Json.Nodes;
using Core.Game.Rendering;
using Core.Game.Rendering.BuildMode;
using Core.Game.Rendering.Selection;
using Sadk.Presentation.Ui;
using Sadk.Engine.Simulation;

namespace SadkMcp;

// the world clicks, the info box, the action panel and its attack slider, the build menu and street placement: all through
// core.game's build controller and menu selection, as the player's clicks go
public sealed partial class PlayerTools
{
    IReadOnlyDictionary<string, string>? failureTexts;

    IEnumerable<McpTool> SelectionTools()
    {
        yield return Tool("click_cell",
            "A left click on a cell, as the player clicks the world: what lies there is selected and its info box and action buttons " +
            "returned; a free cell where a building fits opens the build menu (its entries returned), one where only a flag fits offers " +
            "the create-flag button; while a street is being placed, the click adds the cell as a waypoint.",
            Schema.Object(("x", Schema.Int("column"), true), ("y", Schema.Int("row"), true)), ClickCell);

        yield return Tool("get_selection",
            "The current selection without clicking: its info box (refreshed: stock, workers, progress, soldiers ...), the action " +
            "buttons with their availability, a pending confirmation, the attack slider, the open build menu or the street being placed.",
            Schema.Object(), async _ => ToolResult.Json(await Selection()));

        yield return Tool("press_action",
            "Presses action button 1..4 of the action panel (see the selection's actions). An action that asks for a confirmation " +
            "(destroy, retreat, abort) runs only with confirm=true. For an attack, set the attack slider first (set_attack_strength).",
            Schema.Object(("button", Schema.Int("the button, 1..4", 1, 4), true), ("confirm", Schema.Bool("answer a confirmation with yes"), false)),
            PressAction);

        yield return Tool("set_attack_strength",
            "Moves the attack slider of the selected enemy military building (selection kind Attack): the share 0..1 of your available " +
            "soldiers to send. Returns the swordsmen and bowmen the slider's labels then show.",
            Schema.Object(("fraction", Schema.Number("0..1", 0, 1), true)), SetAttackStrength);

        yield return Tool("cancel",
            "A right click on the world: closes the build menu, ends the selection or cancels a street being placed.",
            Schema.Object(), async _ => ToolResult.Json(await Cancel()));

        yield return Tool("build",
            "Places a building: clicks the cell (the build menu opens there when a building fits) and presses the menu's button of the " +
            "type, as the player does. The type must fit the cell's build icon (view_map). The construction site and its entrance " +
            "flag appear at once; connect the flag to your streets.",
            Schema.Object(
                ("type", Schema.String("the building's key or name (get_building_types)"), true),
                ("x", Schema.Int("column"), true), ("y", Schema.Int("row"), true)),
            Build);

        yield return Tool("build_street",
            "Builds a street from one of your flags: selects the flag, presses its build-street button and clicks the waypoints in " +
            "order, as the player does; the street is built when a click reaches another flag (or a street, where a flag can split " +
            "it). Each waypoint extends the planned route; give a few cells along the way for a winding route, or just the target " +
            "flag. With end_with_flag the street ends on its last waypoint, a free cell: the player clicks it again and presses " +
            "'create flag' there.",
            Schema.Object(
                ("from", Schema.Array(Schema.Int("x, y"), "the start flag's cell [x, y]"), true),
                ("waypoints", Schema.Array(Schema.Array(Schema.Int("x, y"), "[x, y]"), "the cells to click, the last one the end"), true),
                ("end_with_flag", Schema.Bool("end on the last waypoint with a new flag"), false)),
            BuildStreet);
    }

    /// <summary>
    /// An action's name as the agent reads it (<c>Action_Building_Destroy</c> as <c>Building_Destroy</c>).
    /// </summary>
    static string ActionName(string action) => action.StartsWith("Action_", StringComparison.Ordinal) ? action["Action_".Length..] : action;

    BuildController Controller()
    {
        Match();
        return screen.Build ?? throw new ToolException("the game screen has no build controller");
    }

    // a click on the world as the player's: what it selects is asked of the thread that holds the world, so the click is taken
    // with a later frame; a click in street mode waits for its plan the same way
    async Task Click(BuildController b, MapPos c)
    {
        bool taken = false;
        b.Click(c, () => taken = true);
        await Until(() => taken, maxWait());
        if (b.Selection.StreetClickPending) await Until(() => !b.Selection.StreetClickPending, maxWait());
    }

    async Task<ToolResult> ClickCell(JsonObject a)
    {
        var b = Controller();
        var c = Cell(a);
        if (!Explored(c)) throw new ToolException($"({c.X}, {c.Y}) is not explored: you cannot see it");
        await Click(b, c);
        return ToolResult.Json(await Selection());
    }

    async Task<JsonObject> Cancel()
    {
        var b = Controller();
        b.RightClick();
        return await Selection();
    }

    async Task<JsonObject> Selection()
    {
        var w = Match();
        var b = Controller();
        var s = b.Selection;
        int local = screen.Local;
        // the buttons' actions and availability are the screen's own answers about the selection: there a frame after it
        await Settled();
        var o = new JsonObject
        {
            ["mode"] = s.Mode switch { 2 => "build_menu", 3 => "street_placement", _ => "select" },
            ["cell"] = s.Cell == MapPos.None ? null : Xy(s.Cell),
            ["kind"] = KindName(s.Kind),
        };
        // the selected object and its info box's content, read as the box reads it (InfoBoxes.Read)
        string? kind = s.Kind;
        var selected = s.Target;
        string headline = b.Box.Headline;
        var (seenTarget, seenBox) = await Seen(live =>
        {
            JsonObject? target = null;
            if (!selected.IsNone)
            {
                target = new JsonObject { ["kind"] = selected.Kind.ToString(), ["id"] = selected.Id.Value };
                if (live.TryGet<IEntityView>(selected.Id, out var e))
                {
                    target["type"] = e.Type?.Key;
                    target["owner"] = e.Owner;
                    target["cell"] = Xy(e.Cell);
                }
            }
            JsonNode? box = kind != SelectionKind.None && kind != SelectionKind.CreateBuilding
                && InfoBoxes.Read(live, kind, selected, headline, local) is { } content ? ModelJson.Of(content) : null;
            return (target, box);
        });
        if (seenTarget is not null) o["target"] = seenTarget;
        if (seenBox is not null) o["info_box"] = seenBox;
        var actions = new JsonArray();
        for (int button = 0; button < 4; button++)
        {
            string? action = s.ShownAction(button);
            if (SelectionActions.Find(action) is not { } known) continue;
            var (available, code) = s.Availability(action);
            var entry = new JsonObject
            {
                ["button"] = button + 1,
                ["action"] = ActionName(known.Name),
                ["label"] = ModelJson.Text(known.Tooltip),
                ["available"] = available,
            };
            if (!available && code > 0 && known.FailureText(FailureTexts(), code) is { } why) entry["why_not"] = ModelJson.Text(why);
            if (known.Confirm) entry["asks_confirmation"] = true;
            actions.Add(entry);
        }
        o["actions"] = actions;
        if (s.PendingConfirmation is { } pending) o["confirmation_pending"] = ActionName(pending);
        if (s.AttackSlider is { Visible: true } slider)
            o["attack_slider"] = new JsonObject
            {
                ["fraction"] = slider.Value,
                ["swordsmen"] = slider.Labels?.Sword,
                ["bowmen"] = slider.Labels?.Bow,
            };
        if (s.Mode == 2 && b.Menu.Visible)
        {
            uint flags = s.Cell == MapPos.None ? 0 : w.Map!.ConstructionFlagsAt(s.Cell, local);
            o["build_menu"] = new JsonArray(BuildMenuModel.For(MyTribe(), flags).Where(e => e.Enabled)
                .Select(e => (JsonNode?)new JsonObject { ["key"] = e.Entry.Key, ["name"] = DisplayName(e.Building.Name), ["size"] = SizeClass(e.Building.Size) }).ToArray());
        }
        if (s.Mode == 3 && s.Street is { Ended: false } street)
            o["street"] = new JsonObject
            {
                ["waypoints"] = new JsonArray(street.Waypoints.Select(p => (JsonNode?)Xy(p)).ToArray()),
                ["planned"] = new JsonArray(street.Plan.Select(p => (JsonNode?)Xy(p)).ToArray()),
                ["complete"] = street.PlanCanComplete,
            };
        return o;
    }

    // the selection kinds are names (core.game.production); the agent reads the part after the mod's prefix
    static string? KindName(string? kind) => kind is null ? "none" : kind.StartsWith("core.game.", StringComparison.Ordinal) ? kind["core.game.".Length..] : kind;

    /// <summary>
    /// The action panel's failure texts (<c>actionfailurecodes</c> of the game screen's layout), read as the panel reads them.
    /// </summary>
    IReadOnlyDictionary<string, string> FailureTexts()
    {
        if (failureTexts is not null) return failureTexts;
        var rc = new Sadk.Presentation.Rendering.RenderContext(ctx);
        var layout = SelectionLayout.Read(rc.Document(UiLayout.IngameFile), rc.Document(UiLayout.TemplatesFile));
        return failureTexts = layout.Panel?.FailureTexts ?? new Dictionary<string, string>();
    }

    async Task<ToolResult> PressAction(JsonObject a)
    {
        var s = Controller().Selection;
        int button = a.Int("button");
        if (button is < 1 or > 4) throw new ToolException("the buttons are 1..4");
        // the buttons as the screen shows them for the selection (their facts come a frame after it)
        await Settled();
        string? shown = s.ShownAction(button - 1);
        if (SelectionActions.Find(shown) is not { } known) throw new ToolException($"button {button} shows no action now");
        var (available, code) = s.Availability(shown);
        if (!available)
        {
            var why = code > 0 ? known.FailureText(FailureTexts(), code) : null;
            throw new ToolException($"{known.Name} is not available now{(why is null ? "" : $": {ModelJson.Text(why)}")}");
        }
        string? pressed = s.Press(button - 1);
        if (pressed is not null && s.PendingConfirmation is not null)
        {
            if (!a.OptBool("confirm"))
            {
                s.Confirm(false);
                throw new ToolException($"{pressed} asks for a confirmation: press again with confirm=true");
            }
            s.Confirm(true);
        }
        var o = new JsonObject { ["pressed"] = ActionName(known.Name) };
        o["selection"] = await Selection();
        return ToolResult.Json(o);
    }

    async Task<ToolResult> SetAttackStrength(JsonObject a)
    {
        var s = Controller().Selection;
        if (s.Kind != SelectionKind.Attack || !s.AttackSlider.Visible) throw new ToolException("no enemy building to attack is selected (click one first)");
        float fraction = (float)Math.Clamp(a.OptNumber("fraction") ?? 1, 0, 1);
        // the panel's slider loads once with the layout's value; a move then goes through OnSliderChanged
        if (s.AttackSlider.Value is null) s.AttackSlider.Load(fraction);
        else s.AttackSlider.SetValue(fraction);
        return ToolResult.Json(await Selection());
    }

    async Task<ToolResult> Build(JsonObject a)
    {
        var b = Controller();
        var m = Map();
        var type = BuildingType(a.String("type"));
        var c = Cell(a);
        int local = screen.Local;
        if (!Explored(c)) throw new ToolException($"({c.X}, {c.Y}) is not explored");
        // from a fresh selection, as a click on the world in mode 1 opens the menu
        if (b.Selection.Mode != 1) b.RightClick();
        if (b.Selection.Mode != 1) b.RightClick();
        await Click(b, c);
        if (b.Selection.Mode != 2)
        {
            var sel = await Selection();
            string found = b.Selection.Kind == SelectionKind.None ? "found no place for a building" : $"selected {KindName(b.Selection.Kind)}";
            // what the click opened instead (a flag box, an object's box) is closed again, as the player right-clicks it away
            b.RightClick();
            throw new ToolException($"no build menu opened at ({c.X}, {c.Y}): the click {found}; " +
                $"the cell's build icons: {IconsOf(m.ConstructionFlagsAt(c, local))}. Selection: {sel.ToJsonString()}");
        }
        var entries = BuildMenuModel.For(MyTribe(), m.ConstructionFlagsAt(c, local));
        var entry = entries.FirstOrDefault(e => e.Entry == type);
        if (entry is not { Enabled: true })
        {
            b.RightClick();
            throw new ToolException($"{type.Key} does not fit at ({c.X}, {c.Y}) (icons: {IconsOf(m.ConstructionFlagsAt(c, local))}); " +
                $"the menu offers {string.Join(", ", entries.Where(e => e.Enabled).Select(e => e.Entry.Key))}");
        }
        // the menu button's send (BuildController.Choose → core.game.build) and the menu closed
        if (BuildParams.For(entry, c) is not { } p)
        {
            b.RightClick();
            throw new ToolException($"{type.Key} has no command id; the menu cannot place it");
        }
        ctx.Intents.Emit("core.game.build", ("type", p.Type), ("x", p.X), ("y", p.Y));
        if (b.Selection.Mode == 2) b.RightClick();
        // the bus hands the intent to core.game's handler with the next frame, the command runs between two ticks: the site is
        // asked for until it stands
        JsonObject? site = null;
        var time = System.Diagnostics.Stopwatch.StartNew();
        while (site is null && time.Elapsed.TotalSeconds < 2)
        {
            await nextFrame();
            site = await Seen(live => live.Map?.ObjectAt(c, EntityKind.Building) is { IsValid: true } id && live.TryGet<IBuildingView>(id, out var placed)
                                      && placed.Owner == local ? BuildingJson(live, placed, local) : null);
        }
        if (site is null) throw new ToolException($"the game did not place {type.Key} at ({c.X}, {c.Y})");
        // the site and its flag drawn, so that a click finds them
        await Settled();
        return ToolResult.Json(new JsonObject { ["placed"] = site });
    }

    static string IconsOf(uint f)
    {
        var parts = new List<string>();
        if ((f & ConstructionBits.Large) != 0) parts.Add("large");
        else if ((f & ConstructionBits.Medium) != 0) parts.Add("medium");
        else if ((f & ConstructionBits.Small) != 0) parts.Add("small");
        if ((f & ConstructionBits.Mine) != 0) parts.Add("mine");
        if ((f & ConstructionBits.Ship) != 0) parts.Add("ship");
        if ((f & ConstructionBits.Flag) != 0) parts.Add("flag");
        return parts.Count == 0 ? "none" : string.Join(", ", parts);
    }

    /// <summary>
    /// A street click as the player makes it (<see cref="MenuSelection.ClickInStreetMode"/>): its plan is asked of the simulation's
    /// thread, so the click may wait (<see cref="StreetClick.Pending"/>) until a later frame handles it; the result is then the
    /// selection's <see cref="MenuSelection.LastStreetClick"/>. Pending still after <c>maxWait</c> seconds.
    /// </summary>
    async Task<StreetClick?> ClickStreet(MenuSelection s, MapPos cell)
    {
        var r = s.ClickInStreetMode(cell);
        if (r != StreetClick.Pending) return r;
        return await Until(() => !s.StreetClickPending, maxWait()) ? s.LastStreetClick : StreetClick.Pending;
    }

    async Task<ToolResult> BuildStreet(JsonObject a)
    {
        var b = Controller();
        Match();
        int local = screen.Local;
        var from = a["from"] as JsonArray ?? throw new ToolException("from is [x, y]");
        var start = new MapPos(from[0]!.GetValue<int>(), from[1]!.GetValue<int>());
        var points = (a["waypoints"] as JsonArray ?? throw new ToolException("waypoints is a list of [x, y]"))
            .OfType<JsonArray>().Select(p => new MapPos(p[0]!.GetValue<int>(), p[1]!.GetValue<int>())).ToList();
        if (points.Count == 0) throw new ToolException("give at least one waypoint");
        var s = b.Selection;
        // the core.game.street path: out of any other mode, the flag clicked, its build-street action run
        if (s.Mode != 1) b.RightClick();
        if (s.Mode != 1) b.RightClick();
        await Click(b, start);
        var clicked = s.Target.Id;
        int owner = s.Kind == SelectionKind.Flag ? await Seen(live => live.TryGet<IFlagView>(clicked, out var flag) ? flag.Owner : -1) : -1;
        if (s.Kind != SelectionKind.Flag || owner != local)
            throw new ToolException($"({start.X}, {start.Y}) holds none of your flags (the click selected {KindName(s.Kind)})");
        // the flag's buttons, a frame after the selection; the street mode begins with the answer the press asks for
        await Settled();
        int button = Enumerable.Range(0, 4).FirstOrDefault(i => s.ShownAction(i) == GameActions.FlagBuildStreet, -1);
        if (button < 0 || s.Press(button) != GameActions.FlagBuildStreet || !await Until(() => s.Mode == 3, 2))
            throw new ToolException("the flag offers no build-street action now");
        var clicks = new JsonArray();
        foreach (var p in points)
        {
            if (s.Mode != 3 || s.Street is not { Ended: false }) break;
            var r = await ClickStreet(s, p);
            clicks.Add(new JsonObject { ["cell"] = Xy(p), ["result"] = r?.ToString() ?? "no street mode" });
            if (r == StreetClick.Pending || r == StreetClick.Accepted && s.Street is { PlanCanComplete: true }) break;
        }
        if (a.OptBool("end_with_flag") && s.Mode == 3 && s.Street is { Ended: false, PlanCanComplete: false } open && open.Waypoints.Count > 1)
        {
            // the last waypoint clicked again: the street box (0x12) with "create flag" (MenuSelection.ClickInStreetMode)
            var last = open.Waypoints[^1];
            var r = await ClickStreet(s, last);
            clicks.Add(new JsonObject { ["cell"] = Xy(last), ["result"] = r?.ToString() ?? "no street mode" });
            await Settled();
            int flagButton = Enumerable.Range(0, 4).FirstOrDefault(i => s.ShownAction(i) == GameActions.FlagCreate, -1);
            if (flagButton >= 0 && s.Availability(GameActions.FlagCreate).Available) s.Press(flagButton);
            else clicks.Add(new JsonObject { ["cell"] = Xy(last), ["result"] = "no flag fits there" });
        }
        // the street and its flags drawn, so that a click finds them
        await Settled();
        var o = new JsonObject { ["clicks"] = clicks };
        if (s.Street is { Ended: false } street)
        {
            o["complete"] = street.PlanCanComplete;
            o["planned"] = new JsonArray(street.Plan.Select(c => (JsonNode?)Xy(c)).ToArray());
            if (!street.PlanCanComplete)
                o["note"] = "the street is still being placed: click more cells with click_cell (ending on a flag), or cancel";
        }
        else o["complete"] = s.Mode != 3;
        return ToolResult.Json(o);
    }
}
