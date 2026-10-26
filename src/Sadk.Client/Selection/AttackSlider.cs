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
    readonly int local;

    internal AttackSlider(Func<IWorldView> world, int local)
    {
        this.world = world;
        this.local = local;
    }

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
        var w = world();
        if (!w.TryGet<IBuildingView>(Target, out _) || w.View<IAttackQueries>() is not { } attack) return;
        float min = attack.MinAttackerFraction(local, Target);
        attack.CountAttackersByKind(local, Target, 1f, true);
        float fraction = min < value ? value : min;
        Labels = attack.CountAttackersByKind(local, Target, fraction, true);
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
        var w = world();
        if (!w.TryGet<IBuildingView>(Target, out _) || w.View<IAttackQueries>() is not { } attack) return null;
        float min = attack.MinAttackerFraction(local, Target);
        return min < value ? value : min;
    }
}

// the attack and fight actions (11, 12)
public sealed partial class MenuSelection
{
    AttackSlider? attackSlider;

    /// <summary>
    /// The action panel's attack slider (<c>ActionButtonPanel+0x2b30</c>).
    /// </summary>
    public AttackSlider AttackSlider => attackSlider ??= new AttackSlider(world, Local);

    /// <summary>
    /// <c>ActionButton::RefreshAvailability</c> S 00623da0 for 11 and 12:
    /// <list type="bullet">
    /// <item><description>11 (begin attack): available when <c>Military_IsAttackAvailable</c> S 00575b50 holds for the selected
    /// building and the local player, the code <c>Attack::GetAttackAvailability</c> S 005759f0 (transient cache; the texts
    /// <c>Action_Attack_Begin_&lt;code&gt;</c>);</description></item>
    /// <item><description>12 (retreat): available when the building's fight reference is valid, the fight active
    /// (<c>Fight::IsActive</c> S 00571090) and in phase 0 (<c>Military_IsField8A0Zero</c> S 00570d10), the code its phase
    /// (<c>Fight::GetPhase</c> S 005708a0; the texts <c>Action_Fight_Retreat_&lt;code&gt;</c>).</description></item>
    /// </list>
    /// The original reads the phase of an invalid fight reference too; the remake gives −1 there (no such fight exists while
    /// the box of kind 7 is open: its update closes it first).
    /// </summary>
    (bool Available, int Code)? AttackAvailability(int action)
    {
        switch (action)
        {
            case GameActions.AttackBegin:
            {
                if (commands is null || !commands.TryGetByOriginal(0x2000D, out _) || world().View<IAttackQueries>() is not { } attack)
                    return (false, -1);
                int code = attack.Availability(Local, Target.Id);
                return (code == 0, code);
            }
            case GameActions.FightRetreat:
            {
                if (commands is null || !commands.TryGetByOriginal(0x2000E, out _)) return (false, -1);
                if (FightOfTarget() is not { } f) return (false, -1);
                return (f.Active && f.Phase == FightPhase.Fighting, (int)f.Phase);
            }
            default:
                return null;
        }
    }

    // the selected building's fight (Military+0x70), whatever its state
    IFightView? FightOfTarget()
    {
        var w = world();
        return Target.Kind == GameSelection.Building && w.TryGet<IMilitaryBuildingView>(Target.Id, out var m) && m.UnderAttackBy.IsValid
            && w.TryGet<IFightView>(m.UnderAttackBy, out var f) ? f : null;
    }

    /// <summary>
    /// <c>ExecuteAction</c> S 00623730 for 11 and 12:
    /// <list type="bullet">
    /// <item><description>11: <c>AttackSlider::ExecuteAttack</c> S 00624700: with the target building found and a slider, the
    /// fraction (<see cref="AttackSlider.Fraction"/>) goes out as <c>0x2000D</c> for the selected building
    /// (<c>nGame::System::SendStartAttack</c> S 00781a00: only while a building is selected), then
    /// <c>MenuSelection::ResetAndRefresh(0)</c>;</description></item>
    /// <item><description>12: <c>0x2000E</c> for the selected building when its fight is in phase 0
    /// (<c>Military_IsField8A0Zero</c> S 00570d10), else nothing.</description></item>
    /// </list>
    /// </summary>
    bool ExecuteAttack(int action)
    {
        switch (action)
        {
            case GameActions.AttackBegin:
                if (AttackSlider.Fraction() is not { } fraction) return true;
                // SendStartAttack reads the game's selection (GameTarget)
                if (GameTarget.Kind == GameSelection.Building && GameTarget.Id.IsValid) Send(new StartAttack(GameTarget.Id.Value, fraction));
                ResetAndRefresh(refreshPanel: false);
                return true;
            case GameActions.FightRetreat:
                if (FightOfTarget() is { Phase: FightPhase.Fighting }) Send(new Retreat(Target.Id.Value));
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// The fight box's per-frame test (<c>InfoBoxFight::Update</c> S 006382e0): it stays while the selection is a building whose
    /// fight reference is valid and whose fight is active; otherwise it closes with <c>ResetAndRefresh(0)</c>.
    /// </summary>
    bool FightBoxKeepsTarget() => Target.Kind == GameSelection.Building && SelectionRules.ActiveFightOf(world(), Target.Id) is not null;
}
