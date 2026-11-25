using System.Xml.Linq;
using Core.Game.Rendering.Avatars;
using Core.Game.Rendering.Cinematics;
using Godot;
using Sadk.Formats.Lobby;
using Sadk.Presentation.Ui;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The cinematic panel (<c>PanelCinematic::Create</c> S 0062dbc0, <c>LoadFromXml</c> S 0062dd10, <c>Update</c> S 0062df00): the
/// elements' places for a screen size, the mission block's text block, the speaker slots (<c>CinematicSpeakerSlot</c>
/// S 0062d7b0, S 0062d810, S 0062d3c0), the avatars' descriptions (<c>InGameAvatarData::LoadFromFile</c> S 0068b850), their camera
/// (<c>RenderAvatarAt</c> S 0068c490) and the player avatars' names (<c>Avatar::SetupForPlayer</c> S 0060eac0).
/// </summary>
public sealed class CinematicPanelTests
{
    // the deployments of menucinematic.xml's panel, as the layout gives them
    const string Panel = """
        <panel textMissionSubFont="Chapter_Garamond">
          <avatar0 start="-100 -1" end="120 -1" dist="5.5" heading="-50" elevation="0" alignRight="false"/>
          <avatar1 start="100 -1" end="-120 -1" dist="5.5" heading="50" elevation="0" alignRight="true"/>
          <deployment anchor="center"/>
          <barTop><deployment anchor="top" size="8 107"/></barTop>
          <barBottom><deployment anchor="bottom" size="21 135"/></barBottom>
          <textMissionBlock pos="10 45" font="Head_Garamond"><deployment size="800 87"/></textMissionBlock>
          <textHeadline><deployment pos="23% 45"/></textHeadline>
          <textDescription><deployment pos="23% 75"/></textDescription>
          <miniMap><deployment size="182 182" aligny="top" alignx="right" offset="-20 20"/></miniMap>
          <miniMapFrame><deployment anchor="none" size="208 208" alignx="center" aligny="center" offset="0 0"/></miniMapFrame>
        </panel>
        """;

    static UiElement Layout() => new UiTemplates(XDocument.Parse("<templates/>")).Element(XElement.Parse(Panel));

    [Theory]
    [InlineData(1600, 900)]
    [InlineData(1920, 1200)]
    [InlineData(2560, 1440)]
    public void TheElementsStandWhereTheDeploymentsPutThemOnTheScreen(int w, int h)
    {
        var screen = new Vector2(w, h);
        var p = Layout();
        // the bars: the screen's width (ApplyDock S 004bc570 keeps only the size's height)
        var top = p.Child("barTop").Rect(screen, screen);
        var bottom = p.Child("barBottom").Rect(screen, screen);
        Assert.Equal(new Rect2(0, 0, w, 107), top);
        Assert.Equal(new Rect2(0, h - 135, w, 135), bottom);
        // the mission block at its own pos in pixels under barTop, 800 × 87 (Object::LoadFromXml S 004a76c0)
        Assert.Equal(new Rect2(10, 45, 800, 87), p.Child("textMissionBlock").Rect(top.Size, screen));
        // the caption and the text at 23 % of the screen's width under barBottom
        Assert.Equal(new Vector2(0.23f * w, 45), p.Child("textHeadline").Rect(bottom.Size, screen).Position);
        Assert.Equal(new Vector2(0.23f * w, 75), p.Child("textDescription").Rect(bottom.Size, screen).Position);
        // the minimap at barTop's top right less 20, 20; its frame centred on it
        var map = p.Child("miniMap").Rect(top.Size, screen);
        Assert.Equal(new Rect2(w - 182 - 20, 20, 182, 182), map);
        Assert.Equal(new Rect2(-13, -13, 208, 208), p.Child("miniMapFrame").Rect(map.Size, screen));
    }

    [Fact]
    public void TheMissionBlockSplitsItsTextAtTheTags()
    {
        var fonts = new[] { UiTextBlock.SystemFont, "_sub" };
        var s = UiTextBlock.Parse("<vcenter>Moing!  <_sub>Die Flamme", fonts);
        Assert.Equal(new[] { new UiTextBlock.Segment("Moing!  ", "sys", true), new UiTextBlock.Segment("Die Flamme", "_sub", true) }, s);
        // an unregistered tag is skipped; top / bottom clear the centre bit
        Assert.Equal(new[] { new UiTextBlock.Segment("a", "sys", false), new UiTextBlock.Segment("b", "sys", false) },
            UiTextBlock.Parse("a<bold>b", fonts));
        Assert.False(UiTextBlock.Parse("<vcenter><top>x", fonts)[0].VCenter);
        // RichTextLayout::Render S 004e3d20: the baseline aligned, or centred by half the difference
        Assert.Equal(10, UiTextBlock.SegmentDrop(30, 20, false));
        Assert.Equal(5, UiTextBlock.SegmentDrop(30, 20, true));
        Assert.Equal(0, UiTextBlock.SegmentDrop(30, 30, true));
    }

    static CinematicSpeakerSlot Slot(int i) => CinematicSpeakerSlot.FromLayout(Layout().Child($"avatar{i}"));

    [Fact]
    public void ASpeakerSlidesInAndOutOverHalfASecond()
    {
        var s = Slot(0);
        Assert.Equal(new Vector2I(-100, -1), s.Start);
        Assert.Equal(new Vector2I(120, -1), s.End);
        Assert.Equal(-50, s.Heading);
        s.SetSpeaker("Kostas", true);
        s.Update(0.1f);
        Assert.Equal("Kostas", s.Current);
        Assert.True(s.CurrentFlag);
        Assert.Equal(0.2f, s.Fade, 4);
        for (int i = 0; i < 10; i++) s.Update(0.1f);
        Assert.Equal(1f, s.Fade);
        // y -1 is the screen's last row; slid in, x is end
        Assert.Equal(new Vector2(120, 899), s.Point(new Vector2I(1600, 900)));
        // the same speaker takes a new flag at once
        s.SetSpeaker("Kostas", false);
        Assert.False(s.CurrentFlag);
        // another speaker: the shown one slides out first, then the new one comes in
        s.SetSpeaker("olympus", true);
        s.Update(0.25f);
        Assert.Equal("Kostas", s.Current);
        Assert.Equal(0.5f, s.Fade, 4);
        s.Update(0.25f);
        Assert.Equal("", s.Current);
        Assert.False(s.Shows);
        s.Update(0.1f);
        Assert.Equal("olympus", s.Current);
        Assert.True(s.Shows);
        // none is never drawn
        var n = Slot(0);
        n.SetSpeaker("none", false);
        n.Update(0.1f);
        Assert.False(n.Shows);
    }

    [Fact]
    public void TheRightSlotCountsFromTheScreensRightEdge()
    {
        var s = Slot(1);
        Assert.True(s.AlignRight);
        s.SetSpeaker("Theofanos", false);
        s.Update(0f);
        Assert.Equal(new Vector2(1700, 1199), s.Point(new Vector2I(1600, 1200)));
        for (int i = 0; i < 6; i++) s.Update(0.1f);
        Assert.Equal(new Vector2(1480, 1199), s.Point(new Vector2I(1600, 1200)));
        // smootherstep: half way at half the slide
        Assert.Equal(0.5f, CinematicSpeakerSlot.Ease(0.5f), 5);
        Assert.Equal(0f, CinematicSpeakerSlot.Ease(0f));
        Assert.Equal(1f, CinematicSpeakerSlot.Ease(1f));
    }

    sealed class View : ICinematicView
    {
        public List<string> Preloaded { get; } = new();
        public List<(CinematicSpeaker Left, CinematicSpeaker Right)> Speakers { get; } = new();
        public bool VoicePlaying => false;
        public void PlayVoice(string key) { }
        public void StopVoice() { }
        public void PlayCutscene(CinematicPage page) { }
        public void StopCutscene() { }
        public void ShowTexts(string caption, string text, CinematicSpeaker left, CinematicSpeaker right) => Speakers.Add((left, right));
        public void PreloadSpeaker(string name) => Preloaded.Add(name);
        public void Fade(CinematicPart part, bool shown, float seconds) { }
        public void Music(bool cinematic) { }
        public void Overlays(bool cinematic) { }
        public void Close() { }
    }

    [Fact]
    public void EveryTaggedSpeakerIsPreloadedOnceBeforeTheFirstPage()
    {
        var texts = new Dictionary<string, string>
        {
            ["p1"] = "[none:0][olympus:1]Werte Götter!",
            ["p2"] = "[Kostas:1][Theofanos:0]Oje.",
            ["p3"] = "[Kostas:0][olympus:1]Ganz genau.",
            ["p4"] = "Ohne Sprecher.",
        };
        var view = new View();
        var c = new Cinematic(view, k => texts.TryGetValue(k, out var t) ? t : k);
        c.Show(0);
        foreach (var k in texts.Keys) c.AddPage(new CinematicPage(k, k + "_title", "", Sadk.Engine.Simulation.MapPos.None));
        c.Update(0.01f);
        Assert.Equal(new[] { "none", "olympus", "Kostas", "Theofanos" }, view.Preloaded);
        Assert.Equal(new CinematicSpeaker("none", false), view.Speakers[^1].Left);
        Assert.Equal(new CinematicSpeaker("olympus", true), view.Speakers[^1].Right);
    }

    [Fact]
    public void AnAvatarDescriptionReadsAndRoundTrips()
    {
        static byte[] Str(string s) => BitConverter.GetBytes(s.Length + 1).Concat(System.Text.Encoding.Latin1.GetBytes(s)).Append((byte)0).ToArray();
        var palette = Enumerable.Range(0, 1024).Select(i => (byte)i).ToArray();
        var data = Str("male").Concat(Str("[data]/avatars/model.KEX")).Concat(BitConverter.GetBytes(1))
            .Concat(Str("[data]/avatars/Kostas.KEX")).Concat(Str("[data]/avatars/Kostas_colorindices_luminance.dds")).Concat(palette)
            .Concat(Str("[data]/avatars/male_idle01.KEX")).ToArray();
        var npc = NpcFile.Parse(data);
        Assert.Equal("male", npc.Kind);
        Assert.Equal("[data]/avatars/model.KEX", npc.Skeleton);
        Assert.Equal("[data]/avatars/male_idle01.KEX", npc.Idle);
        Assert.Equal(palette, Assert.Single(npc.Parts).Palette);
        var back = NpcFile.FromXml(npc.ToXml().Root!);
        Assert.Equal(npc.Skeleton, back.Skeleton);
        Assert.Equal(npc.Parts[0].Mesh, back.Parts[0].Mesh);
        Assert.Equal(palette, back.Parts[0].Palette);
        Assert.Throws<InvalidDataException>(() => NpcFile.Parse(data.Append((byte)1).Append((byte)0).Append((byte)0).Append((byte)0).ToArray()));
        Assert.Equal("model", NpcFile.Stem("[data]/avatars/model.KEX"));
        Assert.Equal("Aegypter 1", NpcFile.Stem("game\\npc\\Aegypter 1.npc"));
        // Palette256::CreateTexture S 0050e4a0: an entry's bytes are B, G, R, X
        var colours = AvatarPalette.Colours(new byte[] { 0x1d, 0x3e, 0x8c, 0x00 });
        Assert.Equal(Color.Color8(0x8c, 0x3e, 0x1d), colours[0]);
    }

    [Fact]
    public void EveryShippedAvatarDescriptionReads()
    {
        var dir = Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.UserProfile), "sadk_game", "data", "game", "npc");
        if (!Directory.Exists(dir)) return;
        var files = Directory.GetFiles(dir, "*.npc");
        Assert.NotEmpty(files);
        foreach (var f in files)
        {
            var npc = NpcFile.Parse(File.ReadAllBytes(f));
            Assert.NotEmpty(npc.Parts);
            Assert.NotEqual("", npc.Idle);
        }
    }

    [Fact]
    public void APlayersAvatarIsTheCampaignNameOrTheTribeAndLevel()
    {
        // SetNameFromTribe S 0060e9a0: the tribe's name and the raw level + 1
        Assert.Equal("Bavarian1", AvatarNames.ForPlayer(0, false, true, "Bavarian", 0, "Bavarian_AI_0_1", 1, out bool slot));
        Assert.False(slot);
        Assert.Equal("Egyptian3", AvatarNames.ForPlayer(0, false, false, "Egyptian", 2, "Me", 0, out _));
        // a campaign map (1, 0x65) outside a network game: the map's player name
        Assert.Equal("Garibald", AvatarNames.ForPlayer(1, false, false, "Bavarian", 0, "Garibald", 0, out _));
        Assert.Equal("Garibald", AvatarNames.ForPlayer(0x65, false, true, "Bavarian", 0, "Garibald", 0, out _));
        // a network game: a computer by its tribe, a human's own avatar
        Assert.Equal("Scots2", AvatarNames.ForPlayer(1, true, true, "Scots", 1, "x", 3, out slot));
        Assert.False(slot);
        Assert.Equal("slot_3", AvatarNames.ForPlayer(0, true, false, "Scots", 1, "x", 3, out slot));
        Assert.True(slot);
    }

    [Fact]
    public void TheAvatarsCentreLandsOnItsPoint()
    {
        var screen = new Vector2(1600, 900);
        var target = new Vector3(0, 0.9f, 0);
        var point = new Vector2(1480, 899);
        var region = AvatarView.Region(point, 5.5f, 1.2f, screen, null);
        // the region holds the point and stays on the screen
        Assert.True(region.HasPoint(point));
        Assert.True(new Rect2(Vector2.Zero, screen).Encloses(region));
        var (cam, size, offset) = AvatarView.Frame(point, 5.5f, 50, 0, target, screen, region);
        // project the target through the region's frustum: it lands on the point
        var v = cam.AffineInverse() * target;
        float near = AvatarView.Near, depth = -v.Z;
        var onNear = new Vector2(v.X, v.Y) * near / depth - offset;
        float aspect = region.Size.X / region.Size.Y;
        var px = new Vector2(region.Position.X + (onNear.X / (size * aspect) + 0.5f) * region.Size.X,
                             region.Position.Y + (0.5f - onNear.Y / size) * region.Size.Y);
        Assert.True((px - point).Length() < 0.01f, $"{px} != {point}");
        Assert.Equal(5.5f, depth, 3);
        // Matrix44::PerspectiveFovLH S 006e97e0: the 50° span the screen's width, so a unit across at the target's depth is
        // W / (2 · 5.5 · tan 25°) pixels
        var side = cam.AffineInverse() * (target + cam.Basis.X);
        var onNear2 = new Vector2(side.X, side.Y) * near / -side.Z - offset;
        float px2 = region.Position.X + (onNear2.X / (size * aspect) + 0.5f) * region.Size.X;
        Assert.Equal(1600f / (2f * 5.5f * MathF.Tan(Mathf.DegToRad(25f))), px2 - px.X, 1);
    }

    [Fact]
    public void TheCameraTurnsByMinusTheHeadingFromTheEnginesPlusZ()
    {
        // eye = target + (0, 0, d) · RotationYawPitchRoll(-h, -e, 0) (S 0068c490, S 006e90c0) in the engine's axes, z negated in
        // Godot's: heading -50 (avatar0) puts the eye at engine (+0.77 d, 0, +0.64 d), Godot (+0.77 d, 0, -0.64 d)
        var screen = new Vector2(1600, 900);
        var region = new Rect2(0, 0, 1600, 900);
        var (cam, _, _) = AvatarView.Frame(new Vector2(800, 450), 5.5f, -50, 0, Vector3.Zero, screen, region);
        Assert.Equal(5.5f * MathF.Sin(Mathf.DegToRad(50f)), cam.Origin.X, 3);
        Assert.Equal(-5.5f * MathF.Cos(Mathf.DegToRad(50f)), cam.Origin.Z, 3);
        Assert.Equal(0f, cam.Origin.Y, 3);
        // elevation lifts the eye
        var (up, _, _) = AvatarView.Frame(new Vector2(800, 450), 5.5f, 0, 30, Vector3.Zero, screen, region);
        Assert.Equal(5.5f * 0.5f, up.Origin.Y, 3);
    }
}
