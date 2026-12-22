using Godot;
using Sadk.Engine.Registry;
using Sadk.Engine.Simulation;
using Sadk.Presentation.Ui;

namespace Core.Game.Rendering.Selection;

/// <remarks>
/// <para>
/// the built boxes the view keeps (docs/remake/mod-api.md M12 "Kept info boxes")
/// </para>
/// </remarks>
public sealed partial class InfoBoxView
{
    // a box built: its instance, its frame and members, and what the view wrote into them
    sealed class Built
    {
        public IInfoBox? Box;
        public InfoBoxPart? Part;
        public InfoBoxLayout? Layout;
        public UiElement? Own;
        public int Variant;
        public int SectionsShape;
        public Vector2 LayoutSize;
        public Control? Body;
        public Label? HeadlineLabel;
        public string Headline = "";
        public TextureButton? Close;
        public UiTipButton? Help;
        public ComponentSectionsView? Sections;
        public readonly List<(Control Button, Vector2 Size, Vector2 Offset)> Corners = new();
        public UiElement? Element;
        public readonly Dictionary<string, Control> Members = new(StringComparer.Ordinal);
        public readonly Dictionary<string, UiAlphaFan> Fans = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Written> Writes = new(StringComparer.Ordinal);
        public readonly Dictionary<string, GoodSlot?> Single = new(StringComparer.Ordinal);
        public readonly Dictionary<string, (RegistryEntry Good, string Icon)> Products = new(StringComparer.Ordinal);
        public readonly List<UiTabs> Tabs = new();
        // its frame fades out in the closing copy (Hide)
        public bool Closing;
    }

    // the box shown (null when hidden), and an empty one in its place for the members' lookups while none is
    Built? built;
    readonly Built none = new();
    Built Current => built ?? none;
    // the kept box a new selection shows again once its content is read; the one in the closing copy; the world shown
    Built? reopening, closingBox;
    IWorldView? shownWorld;
    readonly KeptBoxes<Built> keptBoxes = new();
    Action<Built>? dropKept;

    /// <summary>
    /// Whether the view keeps a built box of <paramref name="part"/>'s type to show it again for the next object of the type
    /// (docs/remake/mod-api.md M12 "Kept info boxes"): the base game's own instances that no mod extends. A mod's instance, and
    /// one a mod extends (<see cref="InfoBoxes.Extensions"/>), is made and built for each opening, so the mod's code sees every
    /// call as before.
    /// </summary>
    public static bool Keeps(InfoBoxPart part) => part.GetType().Assembly == typeof(InfoBoxView).Assembly && !part.Extended;

    /// <summary>
    /// The boxes the view keeps.
    /// </summary>
    public int KeptCount => keptBoxes.Count;

    /// <summary>
    /// The controls of the boxes the view keeps, their frames included.
    /// </summary>
    public int KeptNodes()
    {
        int n = 0;
        foreach (var b in keptBoxes.All)
            if (b.Body is { } body && IsInstanceValid(body)) n += Count(body);
        return n;

        static int Count(Node node)
        {
            int c = 1;
            for (int i = 0, k = node.GetChildCount(); i < k; i++) c += Count(node.GetChild(i));
            return c;
        }
    }

    /// <summary>
    /// Drops every kept box but the one shown (the allocation bench's first showings, <c>--alloc-bench-cold-boxes</c>).
    /// </summary>
    internal void DropKept() => keptBoxes.DropAll(DropKeptAction);

    Action<Built> DropKeptAction => dropKept ??= Drop;

    InfoBoxSources Sources(IWorldView? world) => InfoBoxSources.Now(world, Sadk.Engine.Text.Locale.Language, UiScale.Factor);

    void Use(Built? b) => built = b;

    // the kept box of the type when it can show again: built from the same layout and the same sources, not closing
    Built? Reusable(IInfoBox info, InfoBoxLayout box, IWorldView world)
    {
        if (keptBoxes.Find(info, Sources(world), DropKeptAction) is not { } k) return null;
        var own = ui is not null && box.Own is { } xml ? ui.Templates.Element(xml) : null;
        if (k.Closing || k.Layout != box || k.Own != own || k.Part is null || k.Body is not { } body || !IsInstanceValid(body)) return null;
        return k;
    }

    // a box built: kept when its instance is the base game's and its tab controls can go back to their first page
    void Note(Built b)
    {
        if (b.Part is not { } p || b.Box is null || !Keeps(p)) return;
        foreach (var c in b.Members.Values)
            if (c is UiTabs tabs)
            {
                if (tabs.DefaultTab < 0 || tabs.DefaultTab >= tabs.Pages.Count) return;
                b.Tabs.Add(tabs);
            }
        keptBoxes.Keep(b.Box, b, Sources(shownWorld), DropKeptAction);
    }

    // the kept box shown again for the new object (its content read): the frame placed, the headline and the help written, the
    // view's records of its writes forgotten, its tab controls on their first page, the instance's own reset; the refresh that
    // follows writes the members as into a box built anew
    void Reopen(Built k)
    {
        if (built is { } before && before != k)
        {
            Use(null);
            Leave(before);
        }
        Use(k);
        shown = k.Layout!.Element;
        builtVariant = k.Variant;
        Place(k.LayoutSize);
        PlaceCorners(k.LayoutSize.X);
        WriteHolder(k, k.Part!);
        foreach (var w in k.Writes.Values)
        {
            w.Entries.Clear();
            w.Extra = int.MinValue;
        }
        k.Single.Clear();
        k.Products.Clear();
        foreach (var tabs in k.Tabs)
        {
            for (int i = 0; i < tabs.Pages.Count; i++)
                if (i != tabs.DefaultTab)
                {
                    UiTips.ClearAnimations(tabs.Pages[i]);
                    tabs.Pages[i].Visible = false;
                }
            tabs.Select(tabs.DefaultTab, notify: false, fade: false);
        }
        k.Part!.Reopened();
        var body = k.Body!;
        body.ProcessMode = ProcessModeEnum.Inherit;
        body.Visible = true;
        // the frame may stand elsewhere than when the box was shown last (another box's size moved it): its shapes fitted to
        // the whole pixels of where it stands now, as a box built here fits them when it enters the tree
        Refit(body);

        static void Refit(Node node)
        {
            for (int i = 0, n = node.GetChildCount(); i < n; i++)
            {
                var child = node.GetChild(i);
                if (child is SnappedNinePatch or SnappedTextureRect) UiPixelSnap.FitOwner((Control)child);
                Refit(child);
            }
        }
    }

    // the box no longer shown: a kept box waits hidden under the view (its processing stopped), any other is freed
    void Leave(Built b)
    {
        if (b.Box is not null && keptBoxes.Holds(b.Box, b) && b.Body is { } body && IsInstanceValid(body))
        {
            body.Visible = false;
            body.ProcessMode = ProcessModeEnum.Disabled;
            return;
        }
        Free(b);
    }

    static void Free(Built b)
    {
        if (b.Body is { } body && IsInstanceValid(body)) body.QueueFree();
        b.Body = null;
    }

    // a kept box let go: freed, unless it is shown (freed when it is left) or in the closing copy (freed with it)
    void Drop(Built b)
    {
        if (b == built || b.Closing) return;
        Free(b);
    }

    // the closing copy ended: a kept box's frame back under the view, waiting; the copy freed (with any other box's frame)
    void EndClosing()
    {
        var ghost = Closing;
        var b = closingBox;
        Closing = null;
        closingBox = null;
        if (b is not null)
        {
            b.Closing = false;
            if (IsInstanceValid(this) && b.Box is not null && keptBoxes.Holds(b.Box, b) && b.Body is { } body && IsInstanceValid(body))
            {
                body.Reparent(this, false);
                body.Visible = false;
                body.ProcessMode = ProcessModeEnum.Disabled;
            }
            else b.Body = null;
        }
        if (ghost is not null && IsInstanceValid(ghost)) ghost.QueueFree();
    }
}
