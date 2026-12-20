using Godot;
using Sadk.Engine.Intents;
using Sadk.Presentation.Campaign;
using Sadk.Presentation.Ui;

namespace Core.MainMenu;

/// <summary>
/// The campaign panel's controller (<c>PanelCampaign</c>, <see cref="MenuPanelControllers.Campaign"/>; frontend-screens.md §3.3,
/// app-shell.md §3.8): the mission tiles <c>Campaign0..10</c> in the cursor-driven <c>CampaignScroller</c>, the difficulty buttons
/// <c>DiffButton0..3</c>, the mission box <c>CampaignDesc</c> and <c>blackarea</c> behind it (the layout's parts beside the
/// banner, <see cref="MenuPanelContext.Parts"/>). The campaign is the one the layout's root names (<c>campaignName</c>,
/// <c>OnInitLoadXml</c> S 005e0bb0) in <c>campaigns.xml</c>.
/// </summary>
public sealed class CampaignPanelController : IMenuPanelController
{
    MainMenuButton?[] tiles = Array.Empty<MainMenuButton?>();
    readonly UiButton?[] difficultyButtons = new UiButton?[4];
    CampaignData? campaign;
    MenuScroller? scroller;
    int hoveredTile = -1;
    MenuPanelContext c = null!;
    Control? campaignDesc, blackarea;

    /// <summary>
    /// The campaign the panel shows (the table's campaign of the layout's <c>campaignName</c>), or null.
    /// </summary>
    public CampaignData? Campaign => campaign;

    UserProfile Profile => c.Profile;

    /// <inheritdoc/>
    public IEnumerable<MainMenuButton> Buttons => tiles.OfType<MainMenuButton>();

    /// <inheritdoc/>
    public void Build(MenuPanelContext panel)
    {
        c = panel;
        campaignDesc = panel.Part("CampaignDesc");
        blackarea = panel.Part("blackarea");
        var ui = panel.Ui;
        var name = panel.Root.Attr("campaignName");
        var panelElement = panel.Element;
        var panelCampaign = panel.Node;
        scroller = panelCampaign.FindChild("CampaignScroller", true, false) as MenuScroller;
        scroller?.Setup(ui, panelElement.Child("CampaignScroller"));
        tiles = new MainMenuButton?[CampaignRules.MaxTiles];
        for (int i = 0; i < tiles.Length; i++)
        {
            if (scroller?.BigChild.FindChild($"Campaign{i}", true, false) is not MainMenuButton tile) continue;
            tiles[i] = tile;
            int index = i;
            tile.Pressed += () => StartCampaignMap(index);
        }

        // DiffButton0..3: marked when their data is the profile's difficulty (OnInitLoadXml S 005e0bb0)
        var container = panelElement.Child("DiffContainer");
        for (int n = 0; n < difficultyButtons.Length; n++)
        {
            if (panelCampaign.FindChild($"DiffButton{n}", true, false) is not UiButton b) continue;
            difficultyButtons[n] = b;
            int data = container.Child($"DiffButton{n}").Int("data", n);
            b.Marked = data == Profile.Difficulty;
            b.SetMeta("difficulty", data);
            b.SetMeta("description", container.Child($"DiffButton{n}").Child("tip").Attr("description") ?? "");
            b.Pressed += () => OnDifficultyButtonClicked(data);
        }

        // RefreshCampaignTiles only when the layout names a campaign
        if (name is not null)
        {
            var table = CampaignTable.Read(panel.Render.Document(CampaignTable.LayoutFile));
            campaign = table.Find(name);
            if (campaign is null) GD.PrintErr($"core.mainmenu: {CampaignTable.LayoutFile} has no campaign \"{name}\"");
            else RefreshCampaignTiles();
        }

        // S 005df440 fits DiffContainer to its buttons when it shows DiffButton3 (Object::FitToChildrenBounds S 004a14f0); the
        // base game's layout shows the button from the start (core.mainmenu's patches/campaign.xml), so the fit follows the
        // button however it came to stand: once per build, as the original's once per layout load
        if (difficultyButtons[3] is { Visible: true } && container.Exists
            && panelCampaign.FindChild("DiffContainer", true, false) is Control box && box.GetParent() is Control parent)
            ui.FitToChildren(box, container, parent.Size);
    }

    /// <summary>
    /// <c>RefreshCampaignTiles</c> S 005df440: per map its tile's <c>Subline</c> (the map's <c>name</c> as a text key), enabled
    /// with white texts when its prerequisites are completed, else disabled with grey texts; an unlocked tile of a completed map
    /// shows the badge <c>PicPlayed&lt;difficulty&gt;</c>; <c>DiffButton3</c> shows once the campaign's last map is completed
    /// (the original's unlock; the base game's layout shows it from the start, and the container's fit follows in
    /// <c>CampaignBuild</c>). A tile without a map (a campaign of fewer than eleven maps) is disabled: the original would start
    /// past its list.
    /// </summary>
    void RefreshCampaignTiles()
    {
        if (campaign is null) return;
        var states = Profile.MapStates;
        for (int i = 0; i < tiles.Length; i++)
        {
            if (tiles[i] is not { } tile) continue;
            if (i >= campaign.Maps.Count)
            {
                tile.SetEnabled(false);
                continue;
            }
            var map = campaign.Maps[i];
            var state = CampaignRules.Tile(map, states);
            var subline = tile.FindChild("Subline", false, false) as UiNode;
            if (subline?.Label is { } s) s.Text = map.Name;
            tile.SetEnabled(state.Unlocked);
            if (subline is not null) subline.Modulate = state.Unlocked ? Colors.White : MainMenuRules.LockedColour;
            if (state.Badge >= 0 && tile.FindChild($"PicPlayed{state.Badge}", false, false) is Control badge) badge.Visible = true;
        }
        if (difficultyButtons[3] is { } fourth && CampaignRules.FourthDifficultyShown(campaign, states)) fourth.Visible = true;
    }

    /// <summary>
    /// <c>OnDifficultyButtonClicked</c> S 005ded70: the buttons marked as radio buttons, the difficulty kept in the profile
    /// (<c>+0x3c</c>), which is written at once (<c>UserProfile_SaveSettings</c>).
    /// </summary>
    void OnDifficultyButtonClicked(int difficulty)
    {
        foreach (var b in difficultyButtons)
            if (b is not null) b.Marked = b.GetMeta("difficulty").AsInt32() == difficulty;
        Profile.Difficulty = difficulty;
    }

    /// <summary>
    /// <c>StartCampaignMap</c> S 005df2c0 from a tile's click (keys 0x0b..0x15): the event <see cref="CampaignMapChosen"/> with the
    /// map and the difficulty of the highest marked button (2 when none is); core.game's <c>intents.xml</c> starts a new game on it
    /// with the main menu as the way back. The original returns to panel 0 after a match (<c>AppState_ActivateMainScreen</c>
    /// S 005d9ef0 reloads the layout, which switches to panel 0) [inferred].
    /// </summary>
    void StartCampaignMap(int index)
    {
        if (campaign is null || index >= campaign.Maps.Count) return;
        // S 005df2c0 starts with System::ClearWorldActive
        c.Menu?.WriteWorld(MainMenuRules.WorldWrite.CampaignMapStarted);
        var marked = difficultyButtons.Select(b => b is { Marked: true }).ToArray();
        c.Menu?.CloseCredits();
        c.Intents.Emit(new CampaignMapChosen(campaign.Maps[index].FileName, CampaignRules.MarkedDifficulty(marked), campaign.Name, index));
    }

    /// <summary>
    /// Entering the panel forgets the hovered tile and fades <c>blackarea</c> in (<c>SwitchPanel</c> S 005df8b0).
    /// </summary>
    public void Enter(float seconds)
    {
        hoveredTile = -1;
        if (blackarea is not null) UiFader.Of(blackarea).In(seconds, from: 0f);
    }

    /// <summary>
    /// Leaving it forgets the hovered tile, hides <c>CampaignDesc</c>, snaps the scroller and fades <c>blackarea</c> out.
    /// </summary>
    public void Leave(float seconds)
    {
        hoveredTile = -1;
        if (campaignDesc is not null) campaignDesc.Visible = false;
        scroller?.Reset();
        if (blackarea is not null) UiFader.Of(blackarea).Out(seconds);
    }

    /// <summary>
    /// <c>UpdateCampaignMapHover</c> S 005e2d30: the first hovered, enabled, shown tile; when it is another than before,
    /// <c>CampaignDesc</c> shows its map's <c>desc</c>, <c>CampaignHeadline</c> <c>!MISSION &lt;n&gt;</c>, <c>CampaignSubline</c>
    /// its <c>name</c>, and of the pictures <c>CampaignNumberPic&lt;n&gt;</c> only the tile's. The box shows while a tile is
    /// hovered; the remembered tile is kept when none is.
    /// </summary>
    public void Update()
    {
        if (campaignDesc is null || campaign is null) return;
        int hovered = -1;
        for (int i = 0; i < tiles.Length && i < campaign.Maps.Count; i++)
            if (tiles[i] is { Disabled: false } t && t.IsHovered() && t.IsVisibleInTree()) { hovered = i; break; }
        if (hovered >= 0 && hovered != hoveredTile)
        {
            hoveredTile = hovered;
            var map = campaign.Maps[hovered];
            if (campaignDesc is UiNode { Label: { } desc }) desc.Text = map.Description;
            if (campaignDesc.FindChild("CampaignHeadline", false, false) is UiNode { Label: { } headline }) headline.Text = CampaignRules.Headline(hovered);
            if (campaignDesc.FindChild("CampaignSubline", false, false) is UiNode { Label: { } subline }) subline.Text = map.Name;
            for (int n = 0; n < CampaignRules.MaxTiles; n++)
                if (campaignDesc.FindChild($"CampaignNumberPic{n}", false, false) is Control pic) pic.Visible = n == hovered;
        }
        campaignDesc.Visible = hovered >= 0;
    }

    /// <summary>
    /// The hover help of the campaign panel (S 005dfc40): the highest-numbered hovered difficulty button's caption and tip.
    /// </summary>
    public (string Caption, string Description)? Help()
    {
        for (int n = difficultyButtons.Length - 1; n >= 0; n--)
            if (difficultyButtons[n] is { } b && b.IsHovered() && b.IsVisibleInTree())
                return (b.Label?.Text ?? "", b.GetMeta("description").AsString());
        return null;
    }
}
