using Core.Game.ReadModel.Queries;
using Sadk.Session;
using Core.Game.Military;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// The attack slider of the action panel without its view (<c>nMenu::AttackSlider</c>, <c>ActionButtonPanel+0x2b30</c>,
/// <c>menuingame.xml &lt;actionbuttonpanel&gt;&lt;attackslider&gt;</c>; ingame-ui.md §3.7): the building it is bound to, the value
/// of its <c>slider</c> (a <c>Slider2</c>) and the two soldier counts its labels <c>textL</c> (swordsmen) and <c>textR</c>
/// (bowmen) show. Presentation state (sim-boundary.md §7): it reads the simulation only through <see cref="IAttackQueries"/>
/// and reaches it only through the command of <see cref="MenuSelection"/>.
/// <list type="bullet">
/// <item><description><c>ctor</c> S 005ebd30: no slider (+0x288 = 0), the target an invalid unique (+0x290).</description></item>
/// <item><description><c>LoadFromXml</c> S 00624ac0: the child <c>slider</c> (kind 2) bound, <c>OnSliderChanged</c>
/// subscribed to it, the labels updated (<see cref="Load"/>).</description></item>
/// <item><description><c>OnSliderChanged</c> S 00624ab0: every change of the slider updates the labels
/// (<see cref="SetValue"/>).</description></item>
/// <item><description><c>SetSelectionKind</c> S 00616f40: every kind hides the slider first (<c>ResetTipThenHide</c>); kind 6 binds
/// it to the selected building, updates the labels and shows it (<see cref="Bind"/>). Nothing updates the labels per
/// frame.</description></item>
/// </list>
/// </summary>
public sealed class AttackSlider
{
    readonly Func<IWorldView> world;
    readonly Func<IMatchHost?> host;
    readonly int local;
    // the slider's numbers, a standing question of the target and the value (sim-boundary.md §4.4)
    readonly WatchedAnswer<AttackerCounts, AttackerCountsAnswer> counts = new();

    internal AttackSlider(Func<IWorldView> world, int local, Func<IMatchHost?>? host = null)
    {
        this.world = world;
        this.local = local;
        this.host = host ?? (static () => null);
    }

    AttackerCountsAnswer Counts(float value) => counts.Answer(host(), world(), new AttackerCounts(local, Target, value));

    /// <summary>
    /// <c>+0x290</c>: the building the slider is bound to; invalid from the constructor.
    /// </summary>
    public EntityId Target { get; private set; } = EntityId.None;

    /// <summary>
    /// The slider is shown (kind 6).
    /// </summary>
    public bool Visible { get; private set; }

    /// <summary>
    /// The slider's value (<c>Slider2+0x23c</c>), null while no slider is bound (<c>+0x288</c> = 0: the labels and the attack do
    /// nothing).
    /// </summary>
    public float? Value { get; private set; }

    /// <summary>
    /// The counts <c>textL</c> and <c>textR</c> show, null until the labels were first written (they show the layout's text).
    /// </summary>
    public (int Sword, int Bow)? Labels { get; private set; }

    /// <summary>
    /// Raised when the labels were written (the view copies them).
    /// </summary>
    public event Action? LabelsChanged;

    /// <summary>
    /// <c>LoadFromXml</c> S 00624ac0: the slider bound with its value, then <see cref="UpdateLabels"/>.
    /// </summary>
    public void Load(float value)
    {
        Value = value;
        UpdateLabels();
    }

    /// <summary>
    /// <c>OnSliderChanged</c> S 00624ab0: the slider's new value, then <see cref="UpdateLabels"/>.
    /// </summary>
    public void SetValue(float value)
    {
        if (Value is null) return;
        Value = value;
        UpdateLabels();
    }

    /// <summary>
    /// <c>SetSelectionKind</c> S 00616f40, kind 6: the target is the selected building, the labels updated, the slider shown.
    /// </summary>
    public void Bind(EntityId building)
    {
        Target = building;
        UpdateLabels();
        Visible = true;
    }

    /// <summary>
    /// <c>ResetTipThenHide</c> (vtable of the slider, run by <c>SetSelectionKind</c> S 00616f40 for every kind).
    /// </summary>
    public void Hide() => Visible = false;

    /// <summary>
    /// <c>AttackSlider::UpdateLabels</c> S 006247a0: with a slider and a target building that exists, the fraction is the slider's
    /// value but at least <c>Military_GetMinAttackerFraction</c> S 00575f00 (transient cache), and the labels show the swordsmen
    /// (<c>textL</c>) and the bowmen (<c>textR</c>) <c>Military_CountAttackersByKind</c> S 00575fd0 counts at that fraction with
    /// the availability test; otherwise nothing changes. The original first counts at 1.0 into a buffer it never reads; the
    /// call changes only the transient path cache, which the second call fills with the same lengths, so it is made too.
    /// </summary>
    public void UpdateLabels()
    {
        if (Value is not { } value) return;
        if (Counts(value) is not { Known: true } answer) return;
        Labels = answer.AtFraction;
        LabelsChanged?.Invoke();
    }

    /// <summary>
    /// The fraction <c>AttackSlider::ExecuteAttack</c> S 00624700 sends for the target: the slider's value, but at least
    /// <c>Military_GetMinAttackerFraction</c> (transient cache); null without a slider or when the target is gone (the original
    /// then sends nothing).
    /// </summary>
    public float? Fraction()
    {
        if (Value is not { } value) return null;
        if (Counts(value) is not { Known: true } answer) return null;
        return answer.MinFraction < value ? value : answer.MinFraction;
    }
}
