using Godot;

namespace Core.Game.Rendering.Panels;

/// <summary>
/// The rules of a row of player cards without Godot nodes (the statistics' <c>playerInfo&lt;i&gt;</c>, the diplomacy's
/// <c>player&lt;i&gt;</c>; docs/ui-coverage.md "Player listings"): card <c>i</c> shows player slot <c>i</c>, the cards stand
/// where the layout places them, and those that stand inside their container are the ones that fit (the original's six). A
/// match whose players need no more shows those; one whose players need more shows every card the layout has, scrolled card
/// by card, each window of them standing where the first ones stand.
/// </summary>
public static class PlayerCards
{
    /// <summary>
    /// How many cards fit: the leading cards whose rectangle lies inside a container of <paramref name="width"/> (half a pixel
    /// of slack each side); one at least when there is a card.
    /// </summary>
    public static int Fits(IReadOnlyList<Rect2> cards, float width)
    {
        int n = 0;
        while (n < cards.Count && cards[n].Position.X >= -0.5f && cards[n].End.X <= width + 0.5f) n++;
        return Math.Max(n, Math.Min(1, cards.Count));
    }

    /// <summary>
    /// How many cards a match shows: the ones that fit while its players need no more (<paramref name="needed"/>), else every card
    /// of the layout (<paramref name="cards"/>), so the last window is as full as the first.
    /// </summary>
    public static int Shown(int fits, int cards, int needed) => needed <= fits ? Math.Min(fits, cards) : cards;

    /// <summary>
    /// The slots a match's player listing needs: up to the last slot that holds an active player or a start position of the map.
    /// </summary>
    public static int Needed(PlayerRoster players, MapFacts map)
    {
        int needed = 0;
        for (int i = 0; i < players.Slots; i++)
            if (players.IsActive(i)) needed = i + 1;
        for (int i = needed; i < map.Starts.Count; i++)
            if (map.Starts[i] is not null) needed = i + 1;
        return needed;
    }

    /// <summary>
    /// The scroll positions of <paramref name="shown"/> cards of which <paramref name="fits"/> stand in view at once: the first
    /// card in view runs 0 .. shown − fits.
    /// </summary>
    public static int Positions(int shown, int fits) => Math.Max(1, shown - fits + 1);

    /// <summary>
    /// The first card in view for a slider value 0..1 over <paramref name="positions"/> positions.
    /// </summary>
    public static int FirstOf(float value, int positions) =>
        positions <= 1 ? 0 : Math.Clamp((int)MathF.Floor(value * (positions - 1) + 0.5f), 0, positions - 1);

    /// <summary>
    /// How far every card moves left so that card <paramref name="first"/> stands where card 0 stands.
    /// </summary>
    public static float Shift(IReadOnlyList<Rect2> cards, int first) =>
        first <= 0 || first >= cards.Count ? 0f : cards[first].Position.X - cards[0].Position.X;
}

/// <summary>
/// A row of player cards on screen (<see cref="PlayerCards"/>): the cards as the layout built them in their container, and the
/// layout's slider that scrolls them (a <c>slider2</c> of core.game's patches, <c>statistics-players.xml</c>,
/// <c>diplomacy-players.xml</c>), shown only while more cards are shown than fit. It scrolls a card at a time: the cards in view
/// stand where the fitting ones stand, the others are hidden (nothing is clipped, so a card's name above it and its state
/// below stay whole). With no more than fit, nothing of the screen changes: the cards stand where the layout put them and the
/// slider is hidden.
/// </summary>
public sealed class PlayerCardStrip
{
    readonly IReadOnlyList<Control> cards;
    readonly Rect2[] home;
    readonly UiSlider? slider;
    int shown = -1, first;

    /// <param name="container">what the cards stand in</param>
    /// <param name="cards">the cards in slot order, placed by the layout</param>
    /// <param name="slider">the layout's slider over them, or null (the cards past the fitting ones then never show)</param>
    public PlayerCardStrip(Control container, IReadOnlyList<Control> cards, UiSlider? slider)
    {
        this.cards = cards;
        this.slider = slider;
        home = cards.Select(c => new Rect2(c.Position, c.Size)).ToArray();
        Fits = PlayerCards.Fits(home, container.Size.X);
        if (slider is not null)
        {
            slider.Visible = false;
            slider.ValueChanged += v => Scroll(PlayerCards.FirstOf(v, PlayerCards.Positions(shown, Fits)));
        }
    }

    /// <summary>
    /// The cards that stand inside the container at the layout's places.
    /// </summary>
    public int Fits { get; }

    /// <summary>
    /// The cards shown (<see cref="Show"/>).
    /// </summary>
    public int Shown => Math.Max(shown, 0);

    /// <summary>
    /// The first card in view.
    /// </summary>
    public int First => first;

    /// <summary>
    /// Shows the cards a match's players need (<see cref="PlayerCards.Shown"/>): the others hidden; the slider shown, with a
    /// position per first card, while more are shown than fit. Nothing when the count is unchanged.
    /// </summary>
    [Sadk.Engine.HotPath]
    public void Show(int needed)
    {
        int count = PlayerCards.Shown(Fits, slider is null ? Math.Min(Fits, cards.Count) : cards.Count, needed);
        if (count == shown) return;
        shown = count;
        bool scrolls = count > Fits;
        if (slider is not null)
        {
            slider.Visible = scrolls;
            slider.SnapCount = PlayerCards.Positions(count, Fits);
            slider.SetValue(0f, notify: false);
        }
        first = -1;
        Scroll(0);
    }

    /// <summary>
    /// Brings card <paramref name="index"/> into view (the slider follows).
    /// </summary>
    public void Reveal(int index)
    {
        int positions = PlayerCards.Positions(Shown, Fits);
        int to = index < first ? index : index >= first + Fits ? index - Fits + 1 : first;
        to = Math.Clamp(to, 0, positions - 1);
        slider?.SetValue(positions <= 1 ? 0f : (float)to / (positions - 1), notify: false);
        Scroll(to);
    }

    void Scroll(int to)
    {
        if (to == first) return;
        first = to;
        float shift = PlayerCards.Shift(home, to);
        for (int i = 0; i < cards.Count; i++)
        {
            var card = cards[i];
            bool visible = i < shown && i >= to && i < to + Fits;
            if (card.Visible != visible) card.Visible = visible;
            card.Position = home[i].Position - new Vector2(shift, 0);
        }
    }
}
