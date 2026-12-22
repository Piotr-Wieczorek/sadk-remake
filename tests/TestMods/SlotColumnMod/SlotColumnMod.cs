using System.Xml.Linq;
using Core.Game.Rendering.FreeGame;
using Core.Game.Rendering.Options;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace SlotColumnMod;

/// <summary>
/// A client mod over the match set-ups' slot column (docs/remake/mods.md §6.2, the slot scope; <see cref="SlotColumn"/>): its
/// slot settings (<see cref="SlotColumnSettings"/>) stand in every player row of the free game and of a room, the stance shown
/// by a control kind of the mod's own (<see cref="StanceControl"/>), the note left out of the rows (unlisted). The mod keeps no
/// handle: its kind goes with it.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    /// <summary>
    /// The mod's control kind.
    /// </summary>
    public const string Kind = "slotcolumnmod.stance";

    public void OnLoad(ModContext ctx) => ctx.Register<SlotControlKind>(SlotControlKinds.Registry, Kind, new StanceControl());

    public void OnUnload(ModContext ctx) { }
}

/// <summary>
/// The mod's slot settings, declared by attribute: what a simulation part would take per slot (here no part reads them).
/// </summary>
public sealed class SlotColumnSettings
{
    /// <summary>
    /// <c>slotcolumnmod.handicap</c>: a number with a range (the base kind's combo of its steps).
    /// </summary>
    [SlotSetting("handicap", Default = 100, Min = 25, Max = 200, Description = "Production in percent")]
    public IReadOnlyList<int> Handicap { get; set; } = Array.Empty<int>();

    /// <summary>
    /// <c>slotcolumnmod.stance</c>: a list, which the mod's own kind shows.
    /// </summary>
    [SlotSetting("stance", Default = "balanced", Choices = new[] { "defensive", "balanced", "aggressive" }, Description = "Stance")]
    public IReadOnlyList<string> Stance { get; set; } = Array.Empty<string>();

    /// <summary>
    /// <c>slotcolumnmod.motto</c>: a free text (the base kind's edit field).
    /// </summary>
    [SlotSetting("motto", Default = "", Description = "Motto")]
    public IReadOnlyList<string> Motto { get; set; } = Array.Empty<string>();

    /// <summary>
    /// <c>slotcolumnmod.note</c>: unlisted, so no row shows it (a screen of the mod's own would set it).
    /// </summary>
    [SlotSetting("note", Default = "", Unlisted = true)]
    public IReadOnlyList<string> Note { get; set; } = Array.Empty<string>();
}

/// <summary>
/// The mod's control kind: the stance as a combo of its own short labels, tried before the base kinds.
/// </summary>
public sealed class StanceControl : SlotControlKind
{
    static readonly string[] Labels = ["Def", "Bal", "Agg"];

    public override bool Shows(OptionsItem item) => item.Descriptor.Name == "slotcolumnmod.stance";

    public override XElement Element(OptionsItem item, SlotColumnPlace place, int index) => Combo(item.ControlName, Labels, item.Label, place, index);

    public override Action? Bind(Control control, OptionsItem item, OptionsValue value)
    {
        if (control is not UiCombo combo) return null;
        var choices = item.Descriptor.Choices!;
        combo.ItemSelected += i => value.Set(choices[i]);
        return () => combo.Selected = choices.ToList().IndexOf((string)value.Get());
    }
}
