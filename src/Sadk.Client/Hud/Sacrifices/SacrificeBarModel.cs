using Sadk.Engine;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Content;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;

namespace Core.Game.Rendering.Hud.Sacrifices;

/// <summary>
/// The sacrifice bar's places (<c>menuingame.xml &lt;sacrificePanel&gt;</c>, read by <c>SacrificePanel::LoadFromXml</c> S 006265d0): the
/// first <c>buff</c>'s position and size (the sacrifice row's first item), the panel's padding (its <c>size</c> less the item's), the
/// first <c>antibuff</c>'s position (the incoming row) and <c>itemsSpreadX</c> (pixels, converted with <c>nUi_PixelsToRelativeX</c>).
/// The shipped layout gives item (5, 5) 40 × 40, padding (10, 21), antibuff (5, 90), spread 50.
/// </summary>
[ModApi(Since = "0.3")]
public sealed record SacrificeBarLayout(float ItemX, float ItemY, float ItemWidth, float ItemHeight, float PadX, float PadY,
    float AntibuffX, float AntibuffY, float SpreadX)
{
    /// <summary>
    /// The places of the panel's element (<c>SacrificePanel::LoadFromXml</c> S 006265d0: the buttons' deployments
    /// <c>+0x34</c>/<c>+0x3c</c> position and <c>+0x5c</c>/<c>+0x64</c> size, the panel's size less the item's; <c>itemsSpreadX</c> an
    /// integer attribute, 0 when missing).
    /// </summary>
    public static SacrificeBarLayout From(UiElement panel)
    {
        var buff = panel.Child("buff");
        var antibuff = panel.Child("antibuff");
        var item = buff.DeploymentPair("pos") ?? default;
        var size = buff.DeploymentPair("size") ?? default;
        var panelSize = panel.DeploymentPair("size") ?? default;
        var anti = antibuff.DeploymentPair("pos") ?? default;
        return new SacrificeBarLayout(item.X, item.Y, size.X, size.Y, panelSize.X - size.X, panelSize.Y - size.Y, anti.X, anti.Y,
            panel.Int("itemsSpreadX", 0));
    }
}

/// <summary>
/// A gauge of a bar button: the progress bar (<c>progress</c>), the regeneration fan (<c>alphafanRegen</c>) or the research fan
/// (<c>alphafanResearch</c>); shown with its value, or hidden.
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct SacrificeGauge(bool Visible, float Value = 0f)
{
    public static SacrificeGauge Hidden => new(false);

    public static SacrificeGauge Showing(float value) => new(true, value);
}

/// <summary>
/// The state a sacrifice-row button shows (<c>SacrificePanel::UpdateSacrificeButtons</c> S 00625300, its branches in order).
/// </summary>
[ModApi(Since = "0.3")]
public enum SacrificeSlotState
{
    /// <summary>
    /// The ordered sacrifice can start (<c>VillageSacrifice::CanStart</c>): <c>!ready</c>.
    /// </summary>
    Ready,

    /// <summary>
    /// Ordered and its goods are on the way (<c>CheckCanStart</c> 3): <c>!ordered</c>, the delivered share on the bar, the
    /// cool-down's fan while the definition regenerates.
    /// </summary>
    Ordered,

    /// <summary>
    /// Ordered, the definition regenerates (code 6): <c>!blocked</c> with the cool-down's fan.
    /// </summary>
    Blocked,

    /// <summary>
    /// Ordered, the same sacrifice still runs (code 5): <c>!samestillrunning</c>.
    /// </summary>
    SameStillRunning,

    /// <summary>
    /// Ordered, it needs an enemy and there is none (code 7): <c>!noEnemy</c>.
    /// </summary>
    NoEnemy,

    /// <summary>
    /// Ordered with another code (1, 2, 4, 8, or a mod's own above 100): the icon and an empty text only; the tooltip, bar and
    /// fans keep what the button showed before (the original sets nothing else on this path, S 00625750). A mod's code whose
    /// layer names a text (<see cref="ISacrificesView.RefusalText"/>) has that text as the tooltip, the one its start command
    /// is refused with [the remake's own].
    /// </summary>
    OrderedOther,

    /// <summary>
    /// The building's sacrifice runs (state 1): <c>!running</c> with the remaining time.
    /// </summary>
    Running,

    /// <summary>
    /// The building's sacrifice runs while the sacrifice system is paused: <c>!paused</c>; the text keeps the last time.
    /// </summary>
    Paused,

    /// <summary>
    /// The local player's research runs at the building: <c>!researching</c> with the research fan.
    /// </summary>
    Researching,
}

/// <summary>
/// What one visible button of the bar shows: the building it stands for (none for an incoming sacrifice), the definition whose
/// icon it shows (<c>IconConfig::ApplyGoodIconToButton</c> S 0060f120 puts the icon on all four states), its state, the text
/// under it and its tooltip (a text key; null: the button keeps its last one), its gauges (null: kept), its place in the panel
/// in pixels, and for an incoming sacrifice the definition its sacrifice tooltip shows (<c>button +0x450</c>).
/// </summary>
[ModApi(Since = "0.3")]
public readonly record struct SacrificeSlot(EntityId Building, RegistryEntry? Icon, SacrificeSlotState? State, string? Text, string? Tip,
    SacrificeGauge? Bar, SacrificeGauge? RegenFan, SacrificeGauge? ResearchFan)
{
    public float X { get; init; }

    public float Y { get; init; }

    /// <summary>
    /// The incoming sacrifice's definition (the antibuff row's tooltip, kind 1 <c>TooltipSacrifice</c>); null in the sacrifice row.
    /// </summary>
    public RegistryEntry? TooltipSacrifice { get; init; }
}

/// <summary>
/// One frame of the bar: the 15 buttons of each row (null: hidden), the panel's size (null: unchanged) and whether it shows.
/// </summary>
[ModApi(Since = "0.3")]
public sealed class SacrificeBarFrame
{
    internal readonly SacrificeSlot?[] SacrificeSlots = new SacrificeSlot?[SacrificeBarModel.Capacity];
    internal readonly SacrificeSlot?[] IncomingSlots = new SacrificeSlot?[SacrificeBarModel.Capacity];
    // the buildings of the sacrifice row, the update's scratch
    internal readonly List<EntityId> Row = new(SacrificeBarModel.Capacity);

    public IReadOnlyList<SacrificeSlot?> Sacrifices => SacrificeSlots;

    public IReadOnlyList<SacrificeSlot?> Incoming => IncomingSlots;

    public float Width { get; internal set; }

    public float Height { get; internal set; }

    public bool Visible { get; internal set; }
}

/// <summary>
/// The HUD's sacrifice bar top right (<c>nMenu::SacrificePanel</c>, <c>menuingame.xml &lt;sacrificePanel&gt;</c>; ingame-ui.md §3.8.9),
/// as a function of the world's views, read in the binary (<c>SacrificePanel::Update</c> S 006264d0, every frame):
/// <list type="number">
/// <item><description>The sacrifice row's 15 slots are filled in this order, each list stopping when the row is full: the
/// buildings of the local player's running sacrifices in start order (<c>AssignRunningSacrificeSources</c> S 00624dc0, the
/// sacrifice's building reference <c>+0x10</c>, its owner <c>+0x30</c> the local player); the village's sacrifice buildings of
/// the local player whose ordered sacrifice can start or that are ordered (state 3), in the village's order
/// (<c>AssignOwnSacrificeBuildings</c> S 00624c90); the building of the local player's running research
/// (<c>AssignResearchSlot</c> S 00624ef0). The incoming row's 15 slots take the sacrifices other players aim at the local player
/// (<c>AssignIncomingSacrifices</c> S 00625200, <c>CollectIncomingSacrifices</c> S 00662c70). The rest are emptied.</description></item>
/// <item><description>A sacrifice-row slot whose building is gone is hidden; else by the building's sacrifice
/// (<c>UpdateSacrificeButtons</c> S 00625300): ordered and not startable → by <c>CheckCanStart</c> S 00560f20 (3 ordered, 6 blocked,
/// 5 same still running, 7 no enemy, other codes the icon only, a mod's code with its text as the tooltip); startable → ready;
/// running (state 1) → its running sacrifice
/// (<c>VillageSacrifice +0x18</c>; hidden when not found) with its time, or paused; the owner's research at the building →
/// researching; else hidden. The visible buttons stand left to right from the first <c>buff</c>'s place, <c>itemsSpreadX</c>
/// apart; with any shown the panel is <c>itemWidth + spread × (n − 1) + padX</c> wide and <c>itemHeight + padY</c> high.</description></item>
/// <item><description>An incoming slot is hidden when its sacrifice is gone or has expired (<c>Sacrifice::IsExpired</c>); else it
/// shows the definition's icon, the remaining time and the definition's name (<c>UpdateAntibuffButtons</c> S 00625d90). The
/// visible ones stand right to left from <c>panelWidth − antibuffX − itemWidth</c> (the width the sacrifice row has just set, or
/// the last one), <c>itemsSpreadX</c> apart; with any shown the panel becomes <c>max(padX + itemWidth + spread × (n − 1), width)</c>
/// wide and <c>2 itemHeight + 2 padY + padY / 1.5</c> high. When the incoming row is longer than a non-empty sacrifice row, its
/// leftmost buttons stand left of the panel (the start is taken before the panel widens) — the original's look, kept.</description></item>
/// <item><description>The panel shows when either row has a visible button, else it is hidden (its size stays).</description></item>
/// </list>
/// Only the local player's sacrifices are shown (the game screen's player, <c>Game +0xfff4</c>).
/// </summary>
public static class SacrificeBarModel
{
    /// <summary>
    /// The buttons of each row (<c>SacrificePanel::InitAndAttachToParent</c> S 006269b0 resizes both vectors to 15).
    /// </summary>
    public const int Capacity = 15;

    /// <summary>
    /// The text keys of the states (S 00625300).
    /// </summary>
    public static string TipOf(SacrificeSlotState state) => state switch
    {
        SacrificeSlotState.Ready => "!ready",
        SacrificeSlotState.Ordered => "!ordered",
        SacrificeSlotState.Blocked => "!blocked",
        SacrificeSlotState.SameStillRunning => "!samestillrunning",
        SacrificeSlotState.NoEnemy => "!noEnemy",
        SacrificeSlotState.Running => "!running",
        SacrificeSlotState.Paused => "!paused",
        SacrificeSlotState.Researching => "!researching",
        _ => "",
    };

    /// <summary>
    /// A remaining time as both rows write it (S 00625976, S 00625e9f): the ticks as unsigned, tenths of a second; minutes up to
    /// 60 as <c>"%u:%02u"</c>, longer (or a negative remainder) <c>"-"</c>.
    /// </summary>
    public static string Time(int remainingTicks)
    {
        uint ticks = unchecked((uint)remainingTicks);
        uint seconds = ticks / 10;
        uint minutes = seconds / 60;
        if (ticks / 600 >= 61) return "-";
        // every running sacrifice asks in every frame, and its text changes once a second: each text made once
        return Times[seconds] ??= $"{minutes}:{seconds - minutes * 60:00}";
    }

    // the texts of 0:00 to 60:59, the longest time with a text
    static readonly string?[] Times = new string?[61 * 60];

    /// <summary>
    /// <c>Sacrifice::IsExpired</c> S 00660050 from a view's record: <c>u32(elapsed) &gt;= u32(duration)</c>, the elapsed ticks being
    /// <c>duration − remaining</c>.
    /// </summary>
    public static bool IsExpired(RunningSacrificeInfo s)
    {
        int duration = (s.Definition.Definition as SacrificeDef)?.Duration ?? 0;
        return unchecked((uint)(duration - s.RemainingTicks)) >= unchecked((uint)duration);
    }

    /// <summary>
    /// The slots of the sacrifice row (step 1): the building of each slot, <see cref="EntityId.None"/> for a sacrifice without one.
    /// </summary>
    [ReadsWorld]
    public static IReadOnlyList<EntityId> SacrificeRow(ISacrificesView view, Func<EntityId, int?> ownerOf, int local,
        List<EntityId>? into = null)
    {
        var slots = into ?? new List<EntityId>(Capacity);
        slots.Clear();
        // by index: a list's enumerator through its interface is garbage, and the bar asks in every frame
        var running = view.RunningOf(local);
        for (int i = 0; i < running.Count; i++)
        {
            var s = running[i];
            if (slots.Count >= Capacity) return slots;
            if (s.Owner == local) slots.Add(s.Building);
        }
        var buildings = view.SacrificeBuildings;
        for (int i = 0; i < buildings.Count; i++)
        {
            var b = buildings[i];
            if (slots.Count >= Capacity) return slots;
            if (ownerOf(b) != local || view.BuildingState(b) is not { } st) continue;
            if (view.CheckCanStart(b) == 0 || st.State == 3) slots.Add(b);
        }
        // the research's slot: the original writes it without a bound (S 00624ef0) [the remake's own guard]
        if (view.ResearchOf(local) is { } r && slots.Count < Capacity) slots.Add(r.Building);
        return slots;
    }

    /// <summary>
    /// What a sacrifice-row slot shows (step 2), without its place; null when it is hidden.
    /// </summary>
    [ReadsWorld]
    public static SacrificeSlot? Look(ISacrificesView view, Func<EntityId, int?> ownerOf, int local, EntityId building)
    {
        if (!building.IsValid || ownerOf(building) is not { } owner || view.BuildingState(building) is not { } st) return null;
        int code = view.CheckCanStart(building);
        bool canStart = code == 0;
        if (st.State == 3 && !canStart)
        {
            var def = st.Definition;
            SacrificeGauge? Cooldown()
            {
                var cooldowns = view.CooldownsOf(owner);
                for (int i = 0; i < cooldowns.Count; i++)
                    if (cooldowns[i].Definition == def) return SacrificeGauge.Showing(cooldowns[i].Progress);
                return null;
            }
            return code switch
            {
                // S 0062553a: the delivered share on the bar, the cool-down's fan only while the definition regenerates
                3 => Slot(building, def, SacrificeSlotState.Ordered, "", SacrificeGauge.Showing(st.Delivered),
                    Cooldown() ?? SacrificeGauge.Hidden, SacrificeGauge.Hidden),
                // S 00625670: code 6 is a regenerating definition; the original reads its progress unchecked
                6 => Slot(building, def, SacrificeSlotState.Blocked, "", SacrificeGauge.Hidden, Cooldown() ?? SacrificeGauge.Showing(0f),
                    SacrificeGauge.Hidden),
                5 => Slot(building, def, SacrificeSlotState.SameStillRunning, "", SacrificeGauge.Hidden, SacrificeGauge.Hidden, SacrificeGauge.Hidden),
                7 => Slot(building, def, SacrificeSlotState.NoEnemy, "", SacrificeGauge.Hidden, SacrificeGauge.Hidden, SacrificeGauge.Hidden),
                // a mod's code (above 100) with the text its layer names, the start command's refusal text
                _ => new SacrificeSlot(building, def, SacrificeSlotState.OrderedOther, "", view.RefusalText(SacrificeCheck.Start, code), null,
                    null, null),
            };
        }
        if (canStart)
            return Slot(building, st.Definition, SacrificeSlotState.Ready, "", SacrificeGauge.Hidden, SacrificeGauge.Hidden, SacrificeGauge.Hidden);
        if (st.State == 1)
        {
            if (view.ActiveAt(building) is not { } running) return null;
            // S 0062596d: paused, the tooltip only (the text keeps the last time)
            return view.Paused
                ? new SacrificeSlot(building, running.Definition, SacrificeSlotState.Paused, null, TipOf(SacrificeSlotState.Paused),
                    SacrificeGauge.Hidden, SacrificeGauge.Hidden, SacrificeGauge.Hidden)
                : Slot(building, running.Definition, SacrificeSlotState.Running, Time(running.RemainingTicks), SacrificeGauge.Hidden,
                    SacrificeGauge.Hidden, SacrificeGauge.Hidden);
        }
        // S 00625a97: the owner's research at this building; the icon and progress are the local player's research's
        if (view.ResearchOf(owner) is { } here && here.Building == building && view.ResearchOf(local) is { } research)
            return Slot(building, research.Definition, SacrificeSlotState.Researching, "", SacrificeGauge.Hidden, SacrificeGauge.Hidden,
                SacrificeGauge.Showing(research.Progress));
        return null;
    }

    static SacrificeSlot Slot(EntityId building, RegistryEntry? icon, SacrificeSlotState state, string text, SacrificeGauge bar,
        SacrificeGauge regen, SacrificeGauge research) =>
        new(building, icon, state, text, TipOf(state), bar, regen, research);

    /// <summary>
    /// What an incoming slot shows (step 3), without its place; null when it is hidden.
    /// </summary>
    public static SacrificeSlot? IncomingLook(RunningSacrificeInfo s)
    {
        if (IsExpired(s)) return null;
        var name = (s.Definition.Definition as SacrificeDef)?.Name ?? "";
        return new SacrificeSlot(EntityId.None, s.Definition, null, Time(s.RemainingTicks), name, SacrificeGauge.Hidden,
            SacrificeGauge.Hidden, SacrificeGauge.Hidden) { TooltipSacrifice = s.Definition };
    }

    /// <summary>
    /// One frame of the bar (<c>SacrificePanel::Update</c> S 006264d0) for the panel's current <paramref name="width"/> and
    /// <paramref name="height"/>, into <paramref name="into"/> (refilled, so that a bar asking in every frame makes no garbage) or
    /// a new frame.
    /// </summary>
    [ReadsWorld]
    public static SacrificeBarFrame Update(ISacrificesView view, Func<EntityId, int?> ownerOf, int local, SacrificeBarLayout layout,
        float width, float height, SacrificeBarFrame? into = null)
    {
        var frame = into ?? new SacrificeBarFrame();
        // the sacrifice row, left to right (S 00625c54)
        var row = frame.SacrificeSlots;
        Array.Clear(row);
        var buildings = SacrificeRow(view, ownerOf, local, frame.Row);
        float x = layout.ItemX;
        int shown = 0;
        for (int i = 0; i < buildings.Count; i++)
        {
            if (Look(view, ownerOf, local, buildings[i]) is not { } slot) continue;
            row[i] = slot with { X = x, Y = layout.ItemY };
            x += layout.SpreadX;
            shown++;
        }
        if (shown > 0)
        {
            width = layout.SpreadX * (shown - 1) + layout.ItemWidth + layout.PadX;
            height = layout.ItemHeight + layout.PadY;
        }
        // the incoming row, right to left from the width just set (S 00625e3b)
        var incoming = frame.IncomingSlots;
        Array.Clear(incoming);
        var sacrifices = view.IncomingOf(local);
        x = width - layout.AntibuffX - layout.ItemWidth;
        int shownIncoming = 0;
        for (int i = 0; i < sacrifices.Count && i < Capacity; i++)
        {
            if (IncomingLook(sacrifices[i]) is not { } slot) continue;
            incoming[i] = slot with { X = x, Y = layout.AntibuffY };
            x -= layout.SpreadX;
            shownIncoming++;
        }
        if (shownIncoming > 0)
        {
            float needed = layout.PadX + layout.ItemWidth + layout.SpreadX * (shownIncoming - 1);
            width = needed <= width ? width : needed;
            height = layout.ItemHeight * 2f + layout.PadY * 2f + layout.PadY / 1.5f;
        }
        frame.Width = width;
        frame.Height = height;
        frame.Visible = shown > 0 || shownIncoming > 0;
        return frame;
    }
}

/// <summary>
/// The sacrifice bar's question, watched for as long as the bar stands (sim-boundary.md §4.4): its frame for the local player
/// (<see cref="SacrificeBarModel.Update"/>), filled again with every answer. The panel's size is part of the question: an
/// empty row keeps it (<c>SacrificePanel::Update</c> S 006264d0 writes the size only for a shown row).
/// </summary>
/// <param name="Local">the local player</param>
/// <param name="Layout">the panel's layout values</param>
/// <param name="Width">the panel's width now</param>
/// <param name="Height">the panel's height now</param>
[ModApi(Since = "0.3")]
public sealed record SacrificeBarQuestion(int Local, SacrificeBarLayout Layout, float Width, float Height) : IWorldRefill<SacrificeBarFrame>
{
    /// <inheritdoc/>
    public SacrificeBarFrame Answer(IWorldView live, SacrificeBarFrame? into)
    {
        var frame = into ?? new SacrificeBarFrame();
        if (live.View<ISacrificesView>() is { } view)
            return SacrificeBarModel.Update(view, id => live.TryGet<IBuildingView>(id, out var b) ? b.Owner : null, Local, Layout, Width, Height, frame);
        // a match without sacrifices: nothing shown
        Array.Clear(frame.SacrificeSlots);
        Array.Clear(frame.IncomingSlots);
        frame.Width = Width;
        frame.Height = Height;
        frame.Visible = false;
        return frame;
    }
}
