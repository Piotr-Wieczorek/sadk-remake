using Sadk.Engine;
using Godot;
using Sadk.Engine.Content;

namespace Core.Game.Rendering.InfoMaps;

/// <summary>
/// The rules of the info maps 2 and 3 (the original's <c>nMenu::OverlayPanel</c>, ingame-ui.md §3.8.6, hud-panels.md §3.6.1):
/// which overlay belongs to which category, the colours and the screen lift. Pure functions, the original's constants.
/// </summary>
public static class InfoMapRules
{
    /// <summary>
    /// The categories an overlay can carry (the five bytes at overlay +0x1b0, S 0063d870).
    /// </summary>
    public const int Categories = 5;

    /// <summary>
    /// The category <c>btInfoMap2</c> (productivity) toggles.
    /// </summary>
    public const int Productivity = 0;

    /// <summary>
    /// The category <c>btInfoMap3</c> (military) toggles; also every soldier overlay's (<c>CreateSoldierOverlay</c> S 0061f770
    /// stores 1 before <c>EnableCategory</c> S 0063d7b0).
    /// </summary>
    public const int Military = 1;

    /// <summary>
    /// The fight overlays' category (<c>CreateFightOverlay</c> S 0061f830: 4); its layer is on from the start and no button
    /// switches it, so a fight overlay shows whenever its anchor is on the screen.
    /// </summary>
    public const int Fights = 4;

    /// <summary>
    /// A building overlay's category (<c>OverlayPanel::CreateBuildingOverlay</c> S 0061f980): 1 for a barracks (<c>casern</c>,
    /// property +0xf1) or a type with <c>health</c> (+0x8c) above 0 (the military buildings), else 0.
    /// </summary>
    public static int BuildingCategory(BuildingDef b) => b.Military.Casern || b.Health > 0 ? Military : Productivity;

    /// <summary>
    /// The label's colour by productivity in percent [known] (<c>OverlayBuilding::UpdateFromBuilding</c> S 006403c0,
    /// 00640f89..00640fe4: the floats 66.0 at S 007f6f7c and 33.0 at S 007f6f78, strict): above 66 <c>textColGreen</c>, above 33
    /// <c>textColOrange</c>, else <c>textColRed</c>; only the label is coloured, no percent shows (the text of
    /// <c>textProductivity</c>, a child of the hidden progress bar, S 0063f550, is set only for construction and hit points).
    /// </summary>
    public static Color LabelColour(int percent, Color green, Color orange, Color red) => percent > 66 ? green : percent > 33 ? orange : red;

    /// <summary>
    /// The screen lift of a building overlay as a fraction of the screen height (S 0063e770): by the type's size mask, the
    /// first of bit 0 (<c>offsetSmall</c>), bit 1 (<c>offsetMedium</c>), bit 2 (<c>offsetLarge</c>); none for a mask without
    /// these bits (mine, harbour). The lift is the placement classes' (<see cref="BuildMode.PlotLookSet.Lift"/>, the lowest
    /// class that gives one; <paramref name="looks"/> null: the base game's classes alone, the order above).
    /// </summary>
    public static float Lift(int size, float small, float medium, float large, BuildMode.PlotLookSet? looks = null) =>
        (looks ?? BuildMode.PlotLooks.For(null)).Lift(size) switch
        {
            BuildMode.PlotLift.Small => small,
            BuildMode.PlotLift.Medium => medium,
            BuildMode.PlotLift.Large => large,
            _ => 0f,
        };

    /// <summary>
    /// The lift's defaults when the template gives none (the <c>OverlayBuilding</c> constructor, S 0063ed74: small 0.04, medium
    /// 0.06, large 0.09).
    /// </summary>
    public static (float Small, float Medium, float Large) DefaultLift => (0.04f, 0.06f, 0.09f);

    /// <summary>
    /// The layers on from the start: <c>OverlayPanel::LoadFromXml</c> S 0061fc60 turns on 2, 3 and 4 (4 is the fight overlays');
    /// 0 and 1 start off and only <c>btInfoMap2</c> / <c>btInfoMap3</c> switch them (<c>ToggleLayer</c> S 0061faf0).
    /// </summary>
    public static bool[] StartLayers() => new[] { false, false, true, true, true };

    /// <summary>
    /// The overlays' fade in and out (<c>Overlay::SetWorldPosition</c> S 0063d870: 0.2 s, linear).
    /// </summary>
    public const float FadeSeconds = 0.2f;

    /// <summary>
    /// The original's on-screen test of the projected anchor (<c>ProjectToScreen</c> S 004d45b0): <c>0 &lt; x ≤ width</c>,
    /// <c>0 &lt; y ≤ height</c> and in front of the camera.
    /// </summary>
    public static bool OnScreen(Vector2 p, Vector2 viewport, bool inFront) =>
        inFront && p.X > 0 && p.X <= viewport.X && p.Y > 0 && p.Y <= viewport.Y;

    /// <summary>
    /// An overlay's top left corner (S 0063d870): the projected anchor minus half the overlay's own size, lifted by
    /// <paramref name="lift"/> × the screen height.
    /// </summary>
    public static Vector2 Corner(Vector2 anchor, Vector2 size, float lift, float screenHeight) =>
        anchor - size * 0.5f - new Vector2(0, lift * screenHeight);

    /// <summary>
    /// What a building's overlay shows (<c>OverlayBuilding::UpdateFromBuilding</c> S 006403c0), from its state.
    /// </summary>
    public static BuildingOverlayState Building(in BuildingOverlayInput b)
    {
        var s = new BuildingOverlayState { Name = b.Name };
        bool construction = b.RemainingA > 0 || b.RemainingB > 0;
        s.NotShooting = b.Catapult && !b.ProductionEnabled;
        s.NoWorker = construction ? !b.Paused && b.BuilderMissing : b.WorkerLimit > 0 && b.Workers < 1;
        s.ProductionStopped = !s.NoWorker && (construction ? b.Paused
            : b.HasProductivity && (b.Plants || b.Produces) && !b.ProductionEnabled);
        s.NoCoins = b.Casern && !(b.Depot && b.TerritoryBuilding) && b.CoinUpgradeOff;
        s.Hammers = construction;
        if (construction)
        {
            // ((1 − remA) + (1 − remB)) · 0.5, the text the truncated percent
            float p = ((1 - b.RemainingA) + (1 - b.RemainingB)) * 0.5f;
            s.Bar = OverlayBar.Green;
            s.BarValue = p;
            s.Text = Percent(p);
            s.MissingGoods = !s.NoWorker;
            s.GoodsLayout = OverlayGoodsLayout.Construction;
            // the label's colour is left as it was
            return s;
        }
        s.Label = LabelTint.Green;
        if (b.Casern || b.TerritoryBuilding)
        {
            s.Soldiers = true;
            s.Swordsmen = b.Swordsmen;
            s.Bowmen = b.Bowmen;
            s.Label = b.UnderAttack ? LabelTint.Red : LabelTint.Green;
            if (!b.Casern)
            {
                s.Bar = OverlayBar.Red;
                s.BarValue = b.HitpointRatio;
                s.Text = Percent(b.HitpointRatio);
            }
        }
        s.GoodsLayout = b.Casern ? OverlayGoodsLayout.Casern : OverlayGoodsLayout.Production;
        if (b.Produces)
        {
            // without productivity the green, as the productivity colours only its RGB (S 00640fba pushes keepAlpha 1)
            if (!b.HasProductivity)
            {
                s.Label = LabelTint.Green;
                s.LabelRgbOnly = true;
            }
            else
            {
                // [known] Statistics::GetProductivity S 005373b0 (the float at item +0x28) · 100.0; a building without an entry
                // answers −1 (red); strict comparisons
                float v = (b.Productivity ?? -1f) * 100f;
                s.Label = v > 66 ? LabelTint.Green : v > 33 ? LabelTint.Orange : LabelTint.Red;
                s.LabelRgbOnly = true;
            }
            s.MissingGoods = !s.NoWorker;
        }
        return s;
    }

    /// <summary>
    /// The percent text of a building overlay's bar (S 006403c0 at S 006406b7 and S 00640c72): the float times the double 100
    /// (exact), truncated to an integer, then <c>%</c>.
    /// </summary>
    public static string Percent(float ratio)
    {
        int percent = (int)((double)ratio * 100.0);
        // asked for every shown building in every frame: the texts 0 % to 100 % made once
        if ((uint)percent < (uint)Percents.Length) return Percents[percent] ??= $"{percent}%";
        return $"{percent}%";
    }

    static readonly string?[] Percents = new string?[101];

    /// <summary>
    /// A soldier's health ratio as its overlay computes it (<c>OverlaySoldier::UpdateHealthAndColor</c> S 0063dd30): the life
    /// points (<c>+0x1ec</c>) over its good's <c>health</c> (<c>SettlerProperty+0x88</c>), rounded to a float; null when that
    /// health is 0, and then the bars are left as they are.
    /// </summary>
    public static float? HealthRatio(int lifePoints, int health) => health == 0 ? null : (float)((double)lifePoints / health);

    /// <summary>
    /// The health bar a soldier's overlay shows (S 0063dd30; the thresholds are the floats at S 007e7ad0, 0.6, and S 007e2a70,
    /// 0.3, compared as floats): above 0.6 <c>progressGreen</c>, above 0.3 <c>progressYellow</c>, else <c>progressRed</c>. All three
    /// bars get the ratio as their value; exactly one shows.
    /// </summary>
    public static SoldierBar HealthBar(float ratio) => ratio > 0.6f ? SoldierBar.Green : ratio > 0.3f ? SoldierBar.Yellow : SoldierBar.Red;

    /// <summary>
    /// The colours of <c>iconconfig.xml &lt;PlayerColors&gt;</c> by colour index (<c>IconConfig::LoadFromXml</c> S 00611320: the
    /// attributes <c>blue</c>, <c>red</c>, <c>green</c>, <c>yellow</c>, <c>white</c>, <c>black</c>, <c>magenta</c>, <c>grey</c> for
    /// indices 0..7 of the table at S 0087f8c8); an attribute the file leaves out keeps the table's value in the program image
    /// (<see cref="ImagePlayerColours"/>). A soldier's overlay tints its <c>colorIcon</c> with its owner's entry
    /// (<c>Player+0x04</c> <c>colorIndex</c>, S 0060ed40).
    /// </summary>
    public static Color[] PlayerColours(System.Xml.Linq.XElement? node)
    {
        var colours = ImagePlayerColours.ToArray();
        for (int i = 0; i < PlayerColourNames.Length; i++)
            if (UiLayout.Colour((string?)node?.Attribute(PlayerColourNames[i])) is { } c) colours[i] = c;
        return colours;
    }

    /// <summary>
    /// The attribute names of <c>&lt;PlayerColors&gt;</c> in colour-index order (S 00611320; S 007f12f8 <c>blue</c>, S 007f12f4
    /// <c>red</c>, S 007f12c4 <c>grey</c>).
    /// </summary>
    public static readonly string[] PlayerColourNames = { "blue", "red", "green", "yellow", "white", "black", "magenta", "grey" };

    /// <summary>
    /// The player colour table as the program image holds it before <c>iconconfig.xml</c> is read (S 0087f8c8, 16 bytes per
    /// entry).
    /// </summary>
    public static readonly Color[] ImagePlayerColours =
    {
        new(0, 0, 1, 1), new(1, 0, 0, 1), new(0, 1, 0, 1), new(1, 0.9f, 0, 1),
        new(1, 1, 1, 1), new(0.4f, 0.4f, 0.4f, 1), new(1, 0, 1, 1), new(0.1f, 0.7f, 0.7f, 1),
    };

    /// <summary>
    /// The number on a fight overlay's clock in seconds, or null when the clock is hidden (<c>OverlayFight::UpdateDisplay</c>
    /// S 0063e190): the local player leads the attack and the fight is ending (<c>+0xb8</c>) → its end countdown
    /// (<c>+0xb4</c>); else the target is valid, the local player owns it and its demolition countdown (<c>Military+0x90</c>)
    /// runs (≥ 0) → that countdown; shown as <c>(ticks + 9) / 10</c> in integer division (a tick is 100 ms), hidden when that is
    /// −1. An ending fight whose end countdown is still −1 shows 0.
    /// </summary>
    public static int? FightClock(bool localAttacks, bool ending, int endCountdown, bool targetValid, bool localOwnsTarget, int destroyCountdown)
    {
        int ticks;
        if (localAttacks && ending) ticks = endCountdown;
        else if (targetValid && localOwnsTarget && destroyCountdown >= 0) ticks = destroyCountdown;
        else return null;
        int seconds = (ticks + 9) / 10;
        return seconds == -1 ? null : seconds;
    }

    /// <summary>
    /// The picture a clock symbol shows (<c>nMenu::ClockSymbol::Update</c> S 0062ecd0, without <c>blendPics</c>): of its eight
    /// <c>pic0..7</c>, <c>int(seconds since it was loaded × aniSpeed) &amp; 7</c>.
    /// </summary>
    public static int ClockFrame(double seconds, float aniSpeed) => (int)(aniSpeed * (float)seconds) & 7;

    /// <summary>
    /// A clock symbol's counting number (S 0062ecd0, when <c>numberStart</c> ≠ <c>numberEnd</c>): <c>start + (end − start) ×
    /// seconds / duration</c>, truncated, kept between the two.
    /// </summary>
    public static int ClockNumber(int start, int end, float duration, float seconds)
    {
        int value = (int)((float)start + ((double)end - (float)start) * ((double)seconds / duration));
        return Math.Clamp(value, Math.Min(start, end), Math.Max(start, end));
    }
}

/// <summary>
/// The health bars of a soldier's overlay (<c>healthBars[0..2]</c>, the template's <c>progressRed</c>, <c>progressYellow</c>,
/// <c>progressGreen</c>; <c>OverlaySoldier::LoadFromXml</c> S 0063dcb0).
/// </summary>
public enum SoldierBar { Red, Yellow, Green }

/// <summary>
/// A building's state as <c>OverlayBuilding::UpdateFromBuilding</c> S 006403c0 reads it.
/// </summary>
[ModApi(Since = "0.3")]
public record struct BuildingOverlayInput
{
    public BuildingOverlayInput() { }

    /// <summary>The type's name (a text key, <c>prop.name</c>).</summary>
    public string Name { get; init; } = "";
    /// <summary>The construction's two remaining fractions.</summary>
    public float RemainingA { get; init; }
    public float RemainingB { get; init; }
    /// <summary>The construction is paused (+0x78).</summary>
    public bool Paused { get; init; }
    /// <summary>No builder is assigned to the construction (its reference id &lt; 0).</summary>
    public bool BuilderMissing { get; init; }
    /// <summary><c>prop.catapult</c>, <c>workerLimit</c>, <c>productivity</c>, <c>casern</c>, <c>depot</c>, <c>territoryBuilding</c>.</summary>
    public bool Catapult { get; init; }
    public int WorkerLimit { get; init; }
    public bool HasProductivity { get; init; }
    public bool Casern { get; init; }
    public bool Depot { get; init; }
    public bool TerritoryBuilding { get; init; }
    /// <summary>The type plants (<c>plantingDeposit</c> ≠ −1) or produces a good (goods slot 0, <c>HasGoods(0)</c>).</summary>
    public bool Plants { get; init; }
    public bool Produces { get; init; }
    /// <summary>The workers linked.</summary>
    public int Workers { get; init; }
    /// <summary><c>Production::IsEnabled</c> (a barracks: any training switched on).</summary>
    public bool ProductionEnabled { get; init; } = true;
    /// <summary>The barracks' coin upgrade is switched off.</summary>
    public bool CoinUpgradeOff { get; init; }
    /// <summary>The soldiers of each kind, the garrison's and the stored ones.</summary>
    public int Swordsmen { get; init; }
    public int Bowmen { get; init; }
    /// <summary>The building's military holds a fight reference.</summary>
    public bool UnderAttack { get; init; }
    /// <summary><c>Hitpoints::GetRatio</c>.</summary>
    public float HitpointRatio { get; init; }
    /// <summary><c>Statistics::GetProductivity</c>, 0..1, or null for a building without an entry.</summary>
    public float? Productivity { get; init; }
}

/// <summary>
/// The bar of a building overlay.
/// </summary>
public enum OverlayBar
{
    /// <summary>Hidden.</summary>
    None,
    /// <summary>The construction's progress (the <c>progressbarGreen</c> pictures, S 0063f550).</summary>
    Green,
    /// <summary>The hit points (the <c>progressbarRed</c> pictures).</summary>
    Red,
}

/// <summary>
/// The label's colour (<c>textColGreen</c>, <c>textColOrange</c>, <c>textColRed</c>), or unchanged.
/// </summary>
public enum LabelTint { Keep, Green, Orange, Red }

/// <summary>
/// Which of the template's three layouts places the missing goods (<c>construction…</c>, <c>production…</c>,
/// <c>casern…GoodIcons*</c>).
/// </summary>
public enum OverlayGoodsLayout { Construction, Production, Casern }

/// <summary>
/// What a building overlay shows.
/// </summary>
public record struct BuildingOverlayState
{
    public BuildingOverlayState() { }

    public string Name { get; set; } = "";
    public bool Hammers { get; set; }
    public bool NotShooting { get; set; }
    public bool NoWorker { get; set; }
    public bool ProductionStopped { get; set; }
    public bool NoCoins { get; set; }
    public OverlayBar Bar { get; set; }
    public float BarValue { get; set; }
    /// <summary>The percent under the bar, or null.</summary>
    public string? Text { get; set; }
    public bool Soldiers { get; set; }
    public int Swordsmen { get; set; }
    public int Bowmen { get; set; }
    public LabelTint Label { get; set; }
    /// <summary>Only the colour's RGB is set (the productivity colours keep the alpha).</summary>
    public bool LabelRgbOnly { get; set; }
    /// <summary>The missing goods are shown (<c>UpdateMissingGoodIcons</c> S 0063fd10).</summary>
    public bool MissingGoods { get; set; }
    public OverlayGoodsLayout GoodsLayout { get; set; }
}
