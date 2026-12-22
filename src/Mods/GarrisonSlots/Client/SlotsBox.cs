using Core.Game.Rendering.Selection;
using Core.Game.Village;
using Godot;
using Sadk.Engine.Content;
using Sadk.Engine.Mods;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;

namespace GarrisonSlotsMod;

/// <summary>
/// The client part of the garrison slots: the military box (guard house, tower, fortress) shows the soldiers by slot
/// (<see cref="SlotsBox"/>).
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) => SlotsBox.Register(ctx.Registrar);

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// One slot of the military box: its slot index, its level (−1 the default; set by hand otherwise) and its places, one entry
/// per soldier it holds: the soldiers in it, then the open orders that fill it ("not available"), then the empty places (no
/// good).
/// </summary>
public sealed record SlotGroup(int Slot, int Level, IReadOnlyList<GoodSlot> Places)
{
    /// <summary>
    /// The slot's level was set by hand (it keeps its level: the green glow).
    /// </summary>
    public bool HandSet => Level >= 0;

    public bool Equals(SlotGroup? other) =>
        other is not null && Slot == other.Slot && Level == other.Level && Places.SequenceEqual(other.Places);

    public override int GetHashCode() => HashCode.Combine(Slot, Level, Places.Count);
}

/// <summary>
/// What the military box knows of the slots, read with the box's content on the thread that holds the world
/// (<see cref="SlotsBox.Read"/>).
/// </summary>
public sealed class SlotsShown
{
    /// <summary>
    /// The slots shown, empty for a building without them (the box is the original's then).
    /// </summary>
    public List<SlotGroup> Groups { get; } = new();

    /// <summary>
    /// The levels a slot can be set to, with their soldier goods (<see cref="SlotsView.Levels"/>).
    /// </summary>
    public IReadOnlyList<(int Level, RegistryEntry Good)> Levels { get; set; } = Array.Empty<(int, RegistryEntry)>();

    /// <summary>
    /// The selected building, when it is the local player's (only he sets its slots).
    /// </summary>
    public EntityId Own { get; set; } = EntityId.None;

    /// <summary>
    /// The selected object the slots were read for.
    /// </summary>
    public EntityId Target { get; set; } = EntityId.None;
}

/// <summary>
/// The military box by slot (an extension of core.game's box with a reader of its content,
/// <see cref="InfoBoxes.Extensions"/>): the settler list's buttons are the building's slots (<see cref="SlotsView"/>), a
/// one-soldier slot its soldier's button as the original draws it, a slot of several its soldiers' icons small in the button
/// with one line around them, an empty place the empty icon; a slot set by hand glows green. A click on a slot of the local
/// player's building opens a ring of the levels (the default and the tribe's levels of the building's kind); a choice sends the
/// slot's <c>ComponentAction</c> (<see cref="SlotsType.Action"/>). A building without the slots keeps the original's box.
/// </summary>
public sealed class SlotsBox : InfoBoxExtension
{
    /// <summary>
    /// The list member of the soldiers (<c>menuingame.xml</c> <c>infoboxTerritoryBuilding</c>).
    /// </summary>
    public const string List = "settlerList";

    /// <summary>
    /// The texts of the ring's default choice.
    /// </summary>
    public const string AutoCaption = "!garrisonslots.auto", AutoTip = "!garrisonslots.auto_tip";

    const string Overlay = "garrisonslots";

    List<SlotGroup> drawn = new();
    UiGoodList? drawnOn;
    UiRadialMenu? ring;
    EntityId ringTarget = EntityId.None;

    /// <summary>
    /// Registers the extension of the military box and the reader of its content.
    /// </summary>
    public static void Register(Sadk.Engine.Mods.Registrar to) =>
        to.Register(InfoBoxes.Extensions, "garrisonslots.slots", new BoxExtension(SelectionKind.TerritoryBuilding, _ => new SlotsBox(), Read));

    SlotsShown Slots => Part.Shown.Extra<SlotsShown>();

    /// <inheritdoc cref="SlotsShown.Groups"/>
    public IReadOnlyList<SlotGroup> Groups => Slots.Groups;

    /// <inheritdoc cref="SlotsShown.Levels"/>
    public IReadOnlyList<(int Level, RegistryEntry Good)> Levels => Slots.Levels;

    /// <inheritdoc cref="SlotsShown.Own"/>
    public EntityId Own => Slots.Own;

    /// <summary>
    /// The content's reader, on the thread that holds the world: the building's slots with their soldiers, and the box's
    /// soldier list replaced by one entry per slot.
    /// </summary>
    [ReadsWorld]
    public static void Read(IWorldView world, SelectionTarget target, int local, BoxContent content)
    {
        var shown = content.Extra<SlotsShown>();
        var groups = shown.Groups;
        groups.Clear();
        shown.Own = EntityId.None;
        shown.Target = target.Id;
        shown.Levels = Array.Empty<(int, RegistryEntry)>();
        if (content is not MilitaryShown { Content: { } military } part || target.Kind != GameSelection.Building
            || !world.TryGet<IBuildingView>(target.Id, out var b)
            || world.View<IComponentView>()?.StateOf<SlotsView>(target.Id, SlotsType.Name) is not { Slots.Count: > 0 } view)
            return;
        if (b.Owner == local) shown.Own = target.Id;
        var levels = shown.Levels = view.Levels;
        var summaries = new List<GoodSlot>();
        for (int i = 0; i < view.Slots.Count && i < InfoBoxMilitary.SoldierButtons; i++)
        {
            var slot = view.Slots[i];
            var places = new List<GoodSlot>(slot.Places);
            foreach (var id in slot.Soldiers)
                if (places.Count < slot.Places && world.TryGet<ISoldierView>(id, out var s)) places.Add(InfoBoxMilitary.SoldierEntry(id, s));
            foreach (var good in slot.Orders)
                if (places.Count < slot.Places) places.Add(InfoBoxMilitary.OrderEntry(good));
            while (places.Count < slot.Places) places.Add(new GoodSlot(null));
            groups.Add(new SlotGroup(i, slot.Level, places));
            // the button's own entry: a one-soldier slot's soldier (its click is the ring, so no unit to focus); a slot of several
            // the soldier good of its level (a default slot of several: the kind's only level), whose icons the extension draws small
            summaries.Add(slot.Places == 1 ? places[0] with { Unit = null }
                : new GoodSlot((slot.Level < 0 ? (levels.Count > 0 ? levels[0] : default) : levels.FirstOrDefault(l => l.Level == slot.Level)).Good));
        }
        part.Content = military with { Capacity = groups.Count, Soldiers = summaries.ToArray() };
    }

    /// <summary>
    /// Sets slot <paramref name="slot"/> of the selected building to <paramref name="level"/> (−1: the default): the
    /// component's command through the box's selection; nothing for another player's building.
    /// </summary>
    public void Choose(int slot, int level)
    {
        if (!Own.IsValid) return;
        Part.Selection?.Send(new ComponentAction(Own.Value, SlotsType.Name, SlotsType.Action(slot, level)));
    }

    /// <summary>
    /// The ring's choices for a slot of <paramref name="level"/>: the default, then each level; the one in force pressed.
    /// </summary>
    public IReadOnlyList<(int Level, UiRadialMenu.Choice Choice)> Choices(int level, Func<RegistryEntry, Texture2D?> icon)
    {
        var choices = new List<(int, UiRadialMenu.Choice)>
        {
            (-1, new UiRadialMenu.Choice(Levels.Count > 0 ? icon(Levels[^1].Good) : null, AutoCaption, AutoTip, level < 0)),
        };
        foreach (var (l, good) in Levels)
            choices.Add((l, new UiRadialMenu.Choice(icon(good), $"{l + 1}", (good.Definition as GoodDef)?.Name ?? good.Key ?? "", l == level)));
        return choices;
    }

    public override bool ListClicked(UiGoodList list, int index)
    {
        var groups = Slots.Groups;
        if (list.Name != List || index >= groups.Count) return false;
        if (!Own.IsValid || Part.View is not { } view || index >= list.Items.Count) return true;
        CloseRing();
        var choices = Choices(groups[index].Level, good => view.Look(new GoodSlot(good)).Icon);
        int slot = index;
        ringTarget = Own;
        ring = UiRadialMenu.Open(view, list.Items[index].GetGlobalRect().GetCenter(), choices.Select(c => c.Choice).ToArray(),
            k => Choose(slot, choices[k].Level));
        ring.Closed += () => ring = null;
        return true;
    }

    void CloseRing()
    {
        ring?.Close();
        ring = null;
    }

    public override void Refresh()
    {
        var groups = Slots.Groups;
        // the ring belongs to the building it was opened on
        if (ring is not null && ringTarget != Slots.Target) CloseRing();
        if (Part.View is not { } view || view.Member(List) is not UiGoodList list) return;
        if (ReferenceEquals(list, drawnOn) && drawn.SequenceEqual(groups)) return;
        drawnOn = list;
        drawn = groups.ToList();
        // the list's own empty button picture (the box built it with the icon config's empty good)
        var empty = list.EmptyIcon;
        for (int i = 0; i < list.Items.Count; i++)
        {
            var button = list.Items[i];
            var overlay = button.GetNodeOrNull<Control>(Overlay);
            if (i >= groups.Count)
            {
                if (overlay is not null) overlay.Visible = false;
                if (button.Icon is not null) button.Icon.Visible = true;
                continue;
            }
            overlay ??= MakeOverlay(button);
            overlay.Visible = true;
            Draw(view, button, overlay, groups[i], empty);
        }
    }

    // the overlay of a slot's button: the small icons, the line around them, the glow of a hand-set slot
    static Control MakeOverlay(UiGoodButton button)
    {
        var overlay = new Control { Name = Overlay, MouseFilter = Control.MouseFilterEnum.Ignore, Size = button.Size };
        overlay.AddChild(new Control { Name = "icons", MouseFilter = Control.MouseFilterEnum.Ignore, Size = button.Size });
        overlay.AddChild(new Panel { Name = "frame", ThemeTypeVariation = ThemeVariations.GroupFrame, MouseFilter = Control.MouseFilterEnum.Ignore });
        overlay.AddChild(new Panel
        {
            Name = "glow", ThemeTypeVariation = ThemeVariations.MarkedGlow, MouseFilter = Control.MouseFilterEnum.Ignore, Size = button.Size,
        });
        button.AddChild(overlay);
        return overlay;
    }

    static void Draw(InfoBoxView view, UiGoodButton button, Control overlay, SlotGroup group, Texture2D? empty)
    {
        var icons = overlay.GetNode<Control>("icons");
        var frame = overlay.GetNode<Panel>("frame");
        overlay.GetNode<Panel>("glow").Visible = group.HandSet;
        foreach (var c in icons.GetChildren()) c.QueueFree();
        if (group.Places.Count == 1)
        {
            // the original's button: the soldier, its order, or the empty icon
            if (group.Places[0].Good is null) button.Clear();
            if (button.Icon is not null) button.Icon.Visible = true;
            frame.Visible = false;
            return;
        }
        if (button.Icon is not null) button.Icon.Visible = false;
        // the places in two columns at half the button's size, centred, the line around them
        var cell = button.Size / 2f;
        int rows = (group.Places.Count + 1) / 2;
        var origin = new Vector2(0, (button.Size.Y - rows * cell.Y) / 2f);
        for (int k = 0; k < group.Places.Count; k++)
        {
            var place = group.Places[k];
            var icon = new TextureRect
            {
                Texture = place.Good is null ? empty : view.Look(place).Icon, ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
                StretchMode = TextureRect.StretchModeEnum.Scale, MouseFilter = Control.MouseFilterEnum.Ignore, Size = cell,
                Position = origin + new Vector2(k % 2 * cell.X, k / 2 * cell.Y),
                // an open order is drawn faded (the original's "not available" entry)
                Modulate = place.NotAvailable ? new Color(1, 1, 1, 0.5f) : Colors.White,
            };
            icons.AddChild(icon);
        }
        frame.Visible = true;
        frame.Position = origin - Vector2.One;
        frame.Size = new Vector2(button.Size.X, rows * cell.Y) + 2 * Vector2.One;
    }
}
