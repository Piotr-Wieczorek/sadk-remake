using Godot;
using Sadk.Engine.Simulation;
using Sadk.Engine.Simulation.ReadModel;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <remarks>
/// <para>
/// the kept boxes' check in a running game: the box shown against one built anew (docs/development.md "Game")
/// </para>
/// </remarks>
public sealed partial class InfoBoxView
{
    // the box built anew for the check, its instance, the box it is compared with and the frames still to go
    Built? check, checkOf;
    InfoBoxPart? checkPart;
    int checkFrames;
    bool shownAgain;

    /// <summary>
    /// The last check's result (<see cref="Check"/>): the box's name, whether the box shown was a kept box shown again, and the
    /// differences; null before the first.
    /// </summary>
    internal (string Box, bool Reopened, IReadOnlyList<string> Differences)? LastCheck { get; private set; }

    /// <summary>
    /// Builds the shown box anew beside it, for the same object with a new instance of its type, writes both from each frame's
    /// content and compares the two node trees as the player sees them after <paramref name="frames"/> frames (the layout's
    /// deferred placements done): the result is printed and kept in <see cref="LastCheck"/>. False when no box shows.
    /// </summary>
    internal bool Check(int frames = 3)
    {
        EndCheck();
        LastCheck = null;
        if (!Visible || built is not { Body: not null, Part: { } shownPart, Layout: { } box, Box: { } info } b) return false;
        if (info.Open() is not { } fresh) return false;
        fresh.Init(info, box.Headline, this);
        fresh.Show(shownPart.Shown);
        var size = Size;
        Use(null);
        var keptPart = part;
        part = fresh;
        check = Make(box, fresh);
        checkOf = b;
        checkPart = fresh;
        checkFrames = Math.Max(1, frames);
        fresh.RefreshWithExtensions();
        check.Sections?.Refresh(fresh.Sections);
        part = keptPart;
        Use(b);
        Place(size);
        PlaceCorners(size.X);
        return true;
    }

    // the check's frame: the box built anew written from the content the shown box was written from; compared at its last
    void StepCheck(BoxContent read)
    {
        if (check is not { } c || checkPart is not { } fresh) return;
        if (built != checkOf || checkOf is null)
        {
            GD.Print("core.game.infobox.check: the box changed before the check ended");
            EndCheck();
            return;
        }
        var shownBox = checkOf;
        var size = Size;
        var keptPart = part;
        Use(c);
        part = fresh;
        fresh.Show(read);
        fresh.RefreshWithExtensions();
        c.Sections?.Refresh(fresh.Sections);
        part = keptPart;
        Use(shownBox);
        Place(size);
        PlaceCorners(size.X);
        if (--checkFrames > 0) return;
        var differences = new List<string>();
        if (shownBox.LayoutSize != c.LayoutSize) differences.Add($"layout size {shownBox.LayoutSize} != {c.LayoutSize}");
        Compare(shownBox.Body!, c.Body!, "", differences);
        string name = shownBox.Box?.Name ?? "";
        LastCheck = (name, shownAgain, differences);
        GD.Print($"core.game.infobox.check: {name} ({(shownAgain ? "kept, shown again" : "built")}) for {shownTarget.Kind} {shownTarget.Id}: " +
                 (differences.Count == 0 ? "same as a box built anew" : $"{differences.Count} differences: {string.Join("; ", differences.Take(12))}"));
        EndCheck();
    }

    void EndCheck()
    {
        if (check is { } c) Free(c);
        check = checkOf = null;
        checkPart = null;
    }

    // the two trees as shown: kind, name, visibility, place, size, colour, mouse, tooltip, rich tip, text, picture, state
    static void Compare(Node a, Node b, string path, List<string> differences)
    {
        if (differences.Count > 40) return;
        string at = path.Length == 0 ? "body" : path;
        if (a.GetType() != b.GetType())
        {
            differences.Add($"{at}: {a.GetType().Name} != {b.GetType().Name}");
            return;
        }
        void Differ<T>(string what, T x, T y)
        {
            if (!EqualityComparer<T>.Default.Equals(x, y)) differences.Add($"{at}.{what}: {x} != {y}");
        }
        if (a is CanvasItem ca && b is CanvasItem cb)
        {
            Differ("visible", ca.Visible, cb.Visible);
            if (!ca.Visible && !cb.Visible) return;
            Differ("modulate", ca.Modulate, cb.Modulate);
            Differ("selfModulate", ca.SelfModulate, cb.SelfModulate);
        }
        if (a is Control x && b is Control y)
        {
            if (x.Position.DistanceTo(y.Position) > 0.01f) differences.Add($"{at}.position: {x.Position} != {y.Position}");
            if (x.Size.DistanceTo(y.Size) > 0.01f) differences.Add($"{at}.size: {x.Size} != {y.Size}");
            Differ("scale", x.Scale, y.Scale);
            Differ("mouse", x.MouseFilter, y.MouseFilter);
            Differ("tooltip", x.TooltipText, y.TooltipText);
            Differ("richTip", UiTips.ProviderOf(x), UiTips.ProviderOf(y));
        }
        switch (a)
        {
            case Label la when b is Label lb:
                Differ("text", la.Text, lb.Text);
                Differ("translate", la.AutoTranslateMode, lb.AutoTranslateMode);
                break;
            case TextureRect ta when b is TextureRect tb:
                Differ("texture", Look(ta.Texture), Look(tb.Texture));
                break;
            case NinePatchRect na when b is NinePatchRect nb:
                Differ("texture", Look(na.Texture), Look(nb.Texture));
                break;
            case TextureButton ba when b is TextureButton bb:
                Differ("normal", Look(ba.TextureNormal), Look(bb.TextureNormal));
                Differ("hover", Look(ba.TextureHover), Look(bb.TextureHover));
                Differ("pressedTexture", Look(ba.TexturePressed), Look(bb.TexturePressed));
                break;
        }
        if (a is BaseButton pa && b is BaseButton pb)
        {
            Differ("disabled", pa.Disabled, pb.Disabled);
            Differ("pressed", pa.ButtonPressed, pb.ButtonPressed);
            Differ("hovered", pa.IsHovered(), pb.IsHovered());
        }
        if (a is UiGoodButton ga && b is UiGoodButton gb) Differ("entry", ga.Entry, gb.Entry);
        if (a is UiTabs sa && b is UiTabs sb) Differ("tab", sa.Active, sb.Active);
        if (a is UiProgress ra && b is UiProgress rb) Differ("value", ra.Value, rb.Value);
        string na2 = a.Name, nb2 = b.Name;
        // a node without a name of its own has one Godot made (@Kind@n), other in each tree
        if (!na2.StartsWith('@') || !nb2.StartsWith('@')) Differ("name", na2, nb2);
        int n = a.GetChildCount(), m = b.GetChildCount();
        if (n != m) differences.Add($"{at}: {n} children != {m}");
        for (int i = 0; i < Math.Min(n, m); i++)
        {
            var child = a.GetChild(i);
            string name = child.Name;
            Compare(child, b.GetChild(i), $"{at}/{(name.StartsWith('@') ? i.ToString(System.Globalization.CultureInfo.InvariantCulture) : name)}", differences);
        }

        // a picture as it is drawn: an atlas picture by its atlas and region (a box built anew makes its own of the same picture),
        // a texture from a file by its path, any other by itself
        static string Look(Texture2D? t) => t switch
        {
            null => "",
            AtlasTexture a => $"{Look(a.Atlas)} {a.Region} {a.Margin}",
            _ when t.ResourcePath.Length > 0 => t.ResourcePath,
            _ => $"{t.GetClass()} {t.GetInstanceId()}",
        };
    }
}

