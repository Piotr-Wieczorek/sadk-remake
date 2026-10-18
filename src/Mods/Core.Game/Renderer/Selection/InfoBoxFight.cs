using Godot;
using Core.Game.Rendering.Panels;
using Sadk.Engine.Simulation;

namespace Core.Game.Rendering.Selection;

/// <summary>
/// What the fight box (<c>InfoBoxFight</c>, kind 7, <c>menuingame.xml &lt;infoboxFight&gt;</c>) shows (<c>Show</c> S 00637cc0,
/// <c>Update</c> S 006382e0): the local player's name on the left, the fight's defender (<c>Fight+0x1c</c>) on the right, the
/// attackers' and the defenders' soldiers per kind (<c>FightSoldierList+0x1c/+0x20</c> of the sides <c>+0x78</c> and
/// <c>+0x7c</c>); the defenders' only once the fight started (<c>Military_IsField24Zero</c> S 00570700: the start countdown is
/// 0), else <c>?</c>.
/// </summary>
public sealed record FightBoxContent
{
    /// <summary>
    /// <c>Player_GetDisplayName</c> S 00645da0 of the local player (<c>Show</c> S 00637cc0) and whether it is a text key.
    /// </summary>
    public (string Text, bool IsKey) LocalName { get; init; } = ("", false);

    /// <summary>
    /// <c>Player_GetDisplayName</c> of the fight's defender (<c>Update</c> S 006382e0) and whether it is a text key.
    /// </summary>
    public (string Text, bool IsKey) OpponentName { get; init; } = ("", false);

    /// <summary>
    /// The attackers' swordsmen and bowmen.
    /// </summary>
    public (int Sword, int Bow) Attackers { get; init; }

    /// <summary>
    /// The defenders' swordsmen and bowmen, null while the start countdown runs (the box shows <c>?</c>).
    /// </summary>
    public (int Sword, int Bow)? Defenders { get; init; }
}

/// <summary>
/// The fight box's content from the world's views.
/// </summary>
public static class InfoBoxFight
{
    /// <summary>
    /// <c>InfoBoxFight::Update</c> S 006382e0 for the selected building's active fight (the box closes without one,
    /// <see cref="MenuSelection"/>), with <c>Show</c> S 00637cc0's local name.
    /// </summary>
    public static InfoBoxContent Content(IWorldView world, IBuildingView b, InfoBoxContent content, int local)
    {
        if (SelectionRules.ActiveFightOf(world, b.Id) is not { } f) return content;
        return content with
        {
            Fight = new FightBoxContent
            {
                LocalName = DisplayName(world, local, local),
                OpponentName = DisplayName(world, f.DefenderPlayer, local),
                Attackers = (f.CountByKind(0, 0), f.CountByKind(0, 1)),
                Defenders = f.StartCountdown == 0 ? (f.CountByKind(1, 0), f.CountByKind(1, 1)) : null,
            },
        };
    }

    // Player_GetDisplayName S 00645da0 (DiplomacyRules.DisplayName); a player outside the table has no name
    static (string, bool) DisplayName(IWorldView world, int player, int local)
    {
        if (!PlayerTable.IsSlot(player) || world.View<IPlayersView>() is not { } players) return ("", false);
        var p = players.PlayerOf(player);
        return world is World w ? DiplomacyRules.DisplayName(p, local, w.Setup.MapType, w.Setup.Network) : (p.Name, p.NameIsKey);
    }

    /// <summary>
    /// <c>PulseSoldierCount</c> S 00638180's scaler on the counter's button: from 1.4 to 1.0 (<c>0x3fb33333</c>,
    /// <c>0x3f800000</c>) over 0.5 s (<c>0x3f000000</c>), easing 1, no ping-pong.
    /// </summary>
    public const float PulseFrom = 1.4f, PulseTo = 1f, PulseSeconds = 0.5f;

    /// <summary>
    /// The easing 1 of the toolkit's animations (<c>AnimationScaler::Update</c> S 004d24d0): <c>((6t − 15)t + 10)t³</c>.
    /// </summary>
    public static float Smoother(float t) => ((t * 6f - 15f) * t + 10f) * t * t * t;
}

// the fight box's members
public sealed partial class InfoBoxView
{
    /// <summary>
    /// <c>InfoBoxFight+0x44a8..+0x44b4</c>: the counts last shown (sword and bow of side 0, then of side 1), −1 from the
    /// constructor and for an unknown side; a count that differs pulses. The original's box lives as long as the game screen, so
    /// they survive the box being hidden and shown again.
    /// </summary>
    readonly int[] fightCounts = { -1, -1, -1, -1 };

    /// <summary>
    /// The counts the fight box showed last (<see cref="fightCounts"/>), for the tests.
    /// </summary>
    public IReadOnlyList<int> FightCounts => fightCounts;

    // InfoBoxFight::ctor S 00637d60 and BindChildControls S 00637a10: textVS on the box; per side the picture invisibleL / R on the
    // box, the tactic button (btTactic), the picture container under the side's picture, the soldier buttons soldier0 / soldier1
    // under it with a flash (goodFlashIcon) each, the name label (the element <name>) under the side's picture. Both sides load
    // the same elements tactic, container, soldier0/1, flash0/1 and name.
    void BuildFight(UiElement box, Vector2 size)
    {
        ui!.Kinds.TryAdd(UiFlash.Kind, () => new UiFlash());
        element = box;
        membersKind = SelectionKind.Fight;
        Control? Add(string key, string name, Control parent, Vector2 parentSize, string kind)
        {
            var e = box.Child(name);
            if (!e.Exists) return null;
            var c = ui!.Build(e, parent, parentSize, kind);
            members[key] = c;
            return c;
        }
        Add("textVS", "textVS", body!, size, "label");
        for (int side = 0; side < 2; side++)
        {
            if (Add($"invisible{side}", side == 0 ? "invisibleL" : "invisibleR", body!, size, "picture") is not { } half) continue;
            // the tactic button under the side's picture [known]: S 00637d60 creates tacticButtons[side] (+0xdb0 + side × 0x500)
            // through vtbl+0x90 with the parent invisiblePics[side] (+0x17b0 + side × 0x288), 00637f85..00637f9a; every update
            // hides them
            if (Add($"tactic{side}", "tactic", half, half.Size, "picturebutton") is { } tactic) tactic.Visible = false;
            if (Add($"container{side}", "container", half, half.Size, "picture") is { } container)
                for (int kind = 0; kind < 2; kind++)
                {
                    if (Add($"soldier{side}{kind}", $"soldier{kind}", container, container.Size, "button") is not { } soldier) continue;
                    // the flash under its soldier button [known]: S 00637d60 attaches flash[2 × side + k] through Flash vtbl+8
                    // (Flash::InitAndAttachToParent S 0064b760 → Picture::Create(…, parent)) to soldier[2 × side + k]
                    // (00638051..0063806b, 006380db..006380e5)
                    Add($"flash{side}{kind}", $"flash{kind}", soldier, soldier.Size, UiFlash.Kind);
                }
            Add($"name{side}", "name", half, half.Size, "label");
        }
    }

    // InfoBoxFight::Show S 00637cc0 (the left name) and Update S 006382e0 (the right name, the tactic buttons hidden, the counts
    // with their pulses)
    void RefreshFight(InfoBoxContent content)
    {
        if (content.Fight is not { } f) return;
        SetName("name0", f.LocalName);
        SetName("name1", f.OpponentName);
        for (int side = 0; side < 2; side++)
            if (members.GetValueOrDefault($"tactic{side}") is { } tactic)
                tactic.Visible = false;
        SetCount(0, 0, f.Attackers.Sword, true);
        SetCount(0, 1, f.Attackers.Bow, true);
        if (f.Defenders is { } d)
        {
            SetCount(1, 0, d.Sword, true);
            SetCount(1, 1, d.Bow, true);
        }
        else
        {
            // the unknown side: "?" and the cache −1, no pulse
            SetCount(1, 0, -1, false);
            SetCount(1, 1, -1, false);
        }
    }

    void SetName(string key, (string Text, bool IsKey) name)
    {
        if (members.GetValueOrDefault(key) is not UiNode { Label: { } label }) return;
        // Text::SetText(…, false): set untranslated; a key is translated first (Player_GetDisplayName)
        label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
        label.Text = name.IsKey ? TranslationServer.Translate(name.Text).ToString() : name.Text;
    }

    void SetCount(int side, int kind, int count, bool known)
    {
        int i = side * 2 + kind;
        if (members.GetValueOrDefault($"soldier{side}{kind}") is UiButton { Label: { } label } button)
        {
            label.AutoTranslateMode = AutoTranslateModeEnum.Disabled;
            label.Text = known ? count.ToString(System.Globalization.CultureInfo.InvariantCulture) : "?";
            if (known && count != fightCounts[i]) PulseSoldierCount(side, kind, button);
        }
        fightCounts[i] = known ? count : -1;
    }

    // InfoBoxFight::PulseSoldierCount S 00638180: the flash started, the counter's running animations dropped and a scaler from
    // 1.4 to 1.0 over 0.5 s (easing 1) started on it: AnimationScaler::Start S 004d25e0 keeps the deployment's position and size
    // and ApplyScale S 004d2390 resizes it about its centre (size = base × s, position = base + size × (1 − s) / 2). The caption
    // keeps its offset from the button's top left corner, so it moves with that corner [known]: it is the button's own Text
    // (+0x254), placed only by Button::LayoutCaption S 004afa10 (callers Create 004b056f and LoadFromXml 004b025e, not the
    // scaler), and Text::Draw S 004b43c0 draws it at the owner's absolute position + its pos + offset, unscaled; here the label
    // keeps the place UiButton gave it (top-left anchored, re-placed only when its text resizes it)
    void PulseSoldierCount(int side, int kind, UiButton button)
    {
        var flash = members.GetValueOrDefault($"flash{side}{kind}") as UiFlash;
        flash?.Start();
        if (pulses.Remove(button, out var running) && running.IsValid()) running.Kill();
        if (!button.HasMeta(PulseBaseMeta)) button.SetMeta(PulseBaseMeta, new Rect2(button.Position, button.Size));
        var b = (Rect2)button.GetMeta(PulseBaseMeta);
        void Apply(float t)
        {
            float s = InfoBoxFight.PulseFrom + (InfoBoxFight.PulseTo - InfoBoxFight.PulseFrom) * InfoBoxFight.Smoother(t);
            var size = b.Size * s;
            button.Size = size;
            button.Position = b.Position + b.Size * (1f - s) * 0.5f;
            // the flash re-centres on the scaled button at every step [known]: Deployment::SetSize S 004bca30 (notify) →
            // Object::NotifySizeChanged S 004a0720 → each child's vtbl+0x60 (the flash: Object::RefreshLayout 004a17e0) →
            // Deployment::Relayout S 004bc870 → ApplyAlignment S 004bc0b0, relPos = (parent size − size) / 2 + offset; the template
            // goodFlashIcon centres both axes with no offset
            flash?.Realign();
        }
        Apply(0f);
        var tween = button.CreateTween().SetIgnoreTimeScale().SetPauseMode(Tween.TweenPauseMode.Process);
        tween.TweenMethod(Callable.From<float>(Apply), 0f, 1f, InfoBoxFight.PulseSeconds);
        pulses[button] = tween;
    }

    // the running scaler of each counter (Object::ClearAnimations drops it when the next one starts)
    readonly Dictionary<Control, Tween> pulses = new();

    const string PulseBaseMeta = "pulse_base";
}
