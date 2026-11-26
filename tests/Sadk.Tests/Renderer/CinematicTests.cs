using System.Text;
using Core.Game.Rendering.Cinematics;
using Godot;
using Sadk.Engine.Simulation;
using Sadk.Formats.Container;
using Sadk.Formats.Lua;
using Sadk.Tests.Lua;

namespace Sadk.Tests.Renderer;

/// <summary>
/// The cutscene paths (<c>CameraSpline</c>: <c>AddKey</c> S 0078cf90, <c>RecomputeTangents</c> S 0078c870, <c>SampleTrack</c>
/// S 0078d2b0, <c>Update</c> S 0078d420, <c>IsFinished</c> S 0078d190, <c>OffsetPositions</c> S 0078d4a0, <c>SetLoop</c> S 0078d1c0),
/// their files and the cinematic screen's page rules (<c>nMenu::Cinematic::Update</c> S 005fb3e0).
/// </summary>
public sealed class CinematicTests
{
    static CutscenePath Read(string lua)
    {
        var log = new List<string>();
        var path = CutscenePath.Read(Encoding.Latin1.GetBytes(lua), "test.lua", log.Add);
        Assert.Empty(log);
        return path;
    }

    static void Near(Vector3 expected, Vector3? actual, float eps = 1e-4f)
    {
        Assert.NotNull(actual);
        Assert.True((expected - actual!.Value).Length() < eps, $"{expected} != {actual}");
    }

    [Fact]
    public void KeysFollowEachOtherByTheirDelta()
    {
        var p = Read("cutscene.addPosition(0, 1, 2, 3)\ncutscene.addPosition(4, 5, 6, 7)\ncutscene.addPosition(2.5, 0, 0, 0)\n" +
                     "cutscene.addLookAt(0, 0, 0, 2)\ncutscene.addLookAt(3, 2, 0, 0)\n");
        Assert.Equal(new[] { 0f, 4f, 6.5f }, p.Positions.Keys.Select(k => k.Time));
        Assert.Equal(new[] { 0f, 3f }, p.LookDirections.Keys.Select(k => k.Time));
        Assert.Equal(6.5f, p.Positions.Span);
    }

    [Fact]
    public void AKeyOfAnExistingTimeIsDropped()
    {
        var t = new CutsceneTrack();
        t.Insert(1f, new Vector3(1, 0, 0));
        t.Insert(1f, new Vector3(9, 9, 9));
        Assert.Single(t.Keys);
        Assert.Equal(new Vector3(1, 0, 0), t.Keys[0].Value);
    }

    [Fact]
    public void SegmentsAreHermiteCurvesWithChordTangents()
    {
        var t = new CutsceneTrack();
        var (a, b, c) = (new Vector3(0, 0, 0), new Vector3(10, 0, 0), new Vector3(10, 10, 0));
        t.Append(0, a);
        t.Append(2, b);
        t.Append(2, c);
        // the first segment: out(a) = b − a, in(b) = the chord to the next key, c − b
        Assert.Equal(b - a, t.Keys[0].Out);
        Assert.Equal(c - b, t.Keys[1].In);
        // the last key's in-tangent is the chord from the key before
        Assert.Equal(c - b, t.Keys[2].In);
        Near(CutsceneTrack.Hermite(a, b - a, b, c - b, 0.5f), t.Sample(1f));
        // at s = 0.5: 0.5 a + 0.125 (b − a) + 0.5 b − 0.125 (c − b)
        Near(new Vector3(0.5f * 10 + 0.125f * 10, -0.125f * 10, 0), t.Sample(1f));
        // the keys themselves, and the last key held
        Near(b, t.Sample(2f));
        Near(c, t.Sample(4f));
        Near(c, t.Sample(100f));
    }

    [Fact]
    public void EqualPointsGiveTheUnitXTangent()
    {
        var t = new CutsceneTrack();
        t.Append(0, new Vector3(3, 3, 3));
        t.Append(1, new Vector3(3, 3, 3));
        Assert.Equal(new Vector3(1, 0, 0), t.Keys[0].Out);
    }

    [Fact]
    public void ThePathPlaysInRealTimeAndEndsWithItsPositions()
    {
        var p = Read("cutscene.addPosition(0, 0, 0, 0)\ncutscene.addPosition(2, 4, 0, 0)\n" +
                     "cutscene.addLookAt(0, 0, 0, 5)\ncutscene.addLookAt(10, 5, 0, 0)\n");
        p.Start();
        Near(Vector3.Zero, p.Position);
        // the view direction is normalised
        Near(new Vector3(0, 0, 1), p.LookDirection);
        p.Update(1f);
        Near(new Vector3(2, 0, 0), p.Position);
        Assert.False(p.Finished);
        // only the position track's span counts
        p.Update(1f);
        Assert.True(p.Finished);
    }

    [Fact]
    public void ACellMovesThePositionsOnly()
    {
        var p = Read("cutscene.setRelative()\ncutscene.addPosition(0, 1, 2, 3)\ncutscene.addLookAt(0, 0, -1, 0)\n");
        Assert.True(p.Relative);
        p.Offset(new Vector3(100, 0, 50));
        p.Start();
        Near(new Vector3(101, 2, 53), p.Position);
        Near(new Vector3(0, -1, 0), p.LookDirection);
    }

    [Fact]
    public void ALoopSwingsOverTheLastSegment()
    {
        var p = Read("cutscene.addPosition(0, 0, 0, 0)\ncutscene.addPosition(4, 4, 0, 0)\ncutscene.addPosition(2, 6, 0, 0)\n" +
                     "cutscene.addLookAt(0, 0, 0, 1)\ncutscene.addLookAt(6, 0, 0, 1)\ncutscene.createLoopAtEnd()\n");
        Assert.True(p.Loops);
        // the last segment (4 → 6, 2 s) appended again: the second-to-last key at 8, the last at 10
        Assert.Equal(new[] { 0f, 4f, 6f, 8f, 10f }, p.Positions.Keys.Select(k => k.Time));
        Near(new Vector3(4, 0, 0), p.Positions.Sample(8f));
        p.Start();
        p.Update(8.5f);
        // past the old end plus a segment (8) the time goes back by twice the segment
        Assert.Equal(4.5f, p.Time, 3);
        p.Update(100f);
        Assert.False(p.Finished);
        Assert.InRange(p.Time, 4f, 8f);
    }

    [Fact]
    public void ShortNamesAreTheMapsFilesAndPathsAreFoundByTheirName()
    {
        var own = new List<MapScriptFile>
        {
            new("script/C01_1intro.lua", Array.Empty<byte>()),
            new("script/C07_5farm.lua", Array.Empty<byte>()),
        };
        var files = new CutsceneFiles("C01", own, null);
        Assert.Equal("script/C01_1intro.lua", files.Find("1intro", hasCell: false)?.Name);
        Assert.Equal("script/C07_5farm.lua", files.Find(@"[data]\scripts\campaignMaps\c07_5FARM.lua", hasCell: true)?.Name);
        Assert.Null(files.Find("missing", hasCell: false));
        Assert.Null(files.Find("", hasCell: false));
    }

    /// <summary>
    /// Every shipped cutscene file (<c>*/maps/*_*.lua</c> that call <c>cutscene.</c>) reads without an error: 1162 position keys
    /// and as many view directions (camera-input-cutscenes.md §3.7).
    /// </summary>
    [InstallationFact]
    public void EveryShippedCutsceneFileReads()
    {
        var data = Path.Combine(InstallationFactAttribute.Root, "data");
        int files = 0, positions = 0, looks = 0;
        var log = new List<string>();
        foreach (var f in Directory.EnumerateFiles(data, "*.lua", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal))
        {
            var bytes = SadkContainer.ReadFile(f);
            var text = Encoding.Latin1.GetString(bytes);
            if (!text.Contains("cutscene.addPosition", StringComparison.Ordinal) || text.Contains("function", StringComparison.Ordinal)) continue;
            var converted = Lua50Converter.Convert(bytes, f);
            Assert.True(converted.Success, string.Join("\n", converted.Errors));
            var p = CutscenePath.Read(converted.Output!, f, log.Add);
            files++;
            // the loop of scripts/mapTools/cutscene_circle.lua appends two keys per track
            positions += p.Positions.Keys.Count - (p.Loops ? 2 : 0);
            looks += p.LookDirections.Keys.Count - (p.Loops ? 2 : 0);
        }
        Assert.Empty(log);
        Assert.Equal(187, files);
        Assert.Equal(1162, positions);
        Assert.Equal(1162, looks);
    }

    sealed class View : ICinematicView
    {
        public readonly List<string> Calls = new();
        public bool Voice;
        public bool VoicePlaying => Voice;
        public void PlayVoice(string key) => Calls.Add($"voice {key}");
        public void StopVoice() => Calls.Add("stopvoice");
        public void PlayCutscene(CinematicPage page) => Calls.Add($"cutscene {page.Cutscene} {page.Cell.X},{page.Cell.Y}");
        public void StopCutscene() => Calls.Add("stopcutscene");
        public void ShowTexts(string caption, string text, CinematicSpeaker left, CinematicSpeaker right) =>
            Calls.Add($"texts {caption}|{text}|{left.Name}:{left.Flag}|{right.Name}:{right.Flag}");
        public void Fade(CinematicPart part, bool shown, float seconds) => Calls.Add($"fade {part} {shown} {seconds}");
        public void Music(bool cinematic) => Calls.Add($"music {cinematic}");
        public void Overlays(bool cinematic) => Calls.Add($"overlays {cinematic}");
        public void Close() => Calls.Add("close");

        // the local speed (UserProfile +0x24): every value set, with the number of calls made before it
        public float Speed = 1f;
        public readonly List<(float Speed, int After)> Speeds = new();
        public float LocalSpeed
        {
            get => Speed;
            set
            {
                Speed = value;
                Speeds.Add((value, Calls.Count));
            }
        }
    }

    static readonly Dictionary<string, string> Texts = new()
    {
        ["A"] = "[McDoyle:0][Moped:1]Hello", // 5 characters after the tags
        ["B"] = "0123456789", // 10 characters
    };

    static (Cinematic, View) Started(double simulationSeconds)
    {
        var view = new View();
        var c = new Cinematic(view, k => Texts.GetValueOrDefault(k, k));
        c.Show(simulationSeconds);
        c.AddPage(new CinematicPage("A", "A_title", "1intro", MapPos.None));
        c.AddPage(new CinematicPage("B", "B_title", "", new MapPos(3, 4)));
        c.Update(0f);
        return (c, view);
    }

    [Fact]
    public void AnEarlyCinematicShowsItsFirstPageInTheNextFrame()
    {
        var (c, view) = Started(0.5);
        Assert.Equal(CinematicPhase.FadeIn, c.Phase);
        Assert.Equal(new[] { "fade Hud False 0" }, view.Calls);
        view.Calls.Clear();
        c.Update(0.02f);
        Assert.Equal(CinematicPhase.Playing, c.Phase);
        Assert.Equal(new[]
        {
            "music True", "overlays True", "fade Panel True 0", "cutscene 1intro -1,-1",
            "texts A_title|Hello|McDoyle:False|Moped:True", "voice A",
        }, view.Calls);
        Assert.Equal(0.5f, c.Timer, 4);
    }

    [Fact]
    public void ALateCinematicFadesThroughBlack()
    {
        var (c, view) = Started(10);
        Assert.Equal(new[] { "fade Hud False 1", "fade BlackDesktop True 1" }, view.Calls);
        c.Update(1.4f);
        Assert.Equal(0, c.CurrentPage);
        c.Update(0.2f);
        Assert.Equal(1, c.CurrentPage);
        Assert.Contains("fade Panel True 1", view.Calls);
        Assert.Contains("fade BlackDesktop False 1", view.Calls);
    }

    [Fact]
    public void APageLastsItsTextOrItsVoice()
    {
        var (c, view) = Started(0);
        c.Update(0.01f);
        // page A: 5 characters, 0.5 s
        c.Update(0.3f);
        Assert.Equal(1, c.CurrentPage);
        c.Update(0.3f);
        Assert.Equal(2, c.CurrentPage);
        Assert.Contains("cutscene 1intro -1,-1", view.Calls);
        Assert.DoesNotContain(view.Calls, s => s.StartsWith("cutscene  "));
        // page B (10 characters, 1 s) with a voice that plays on: after its first 0.5 s the voice holds it
        view.Voice = true;
        for (int i = 0; i < 100; i++) c.Update(0.1f);
        Assert.Equal(2, c.CurrentPage);
        Assert.Equal(CinematicPhase.Playing, c.Phase);
        view.Voice = false;
        c.Update(0.1f);
        Assert.Equal(CinematicPhase.Ending, c.Phase);
        Assert.Contains("fade Panel False 1", view.Calls);
    }

    [Fact]
    public void TheEndRestoresTheMatchAndCloses()
    {
        var (c, view) = Started(0);
        c.Update(0.01f);
        c.Skip();
        Assert.Equal(CinematicPhase.Ending, c.Phase);
        view.Calls.Clear();
        c.Update(1.01f);
        Assert.Equal(new[] { "overlays False", "stopvoice", "stopcutscene" }, view.Calls);
        Assert.Equal(CinematicPhase.RestoreHud, c.Phase);
        c.Update(0.51f);
        Assert.Equal(CinematicPhase.RestoreSpeed, c.Phase);
        Assert.Contains("fade Hud True 1", view.Calls);
        Assert.Contains("music False", view.Calls);
        c.Update(1.01f);
        Assert.Equal(CinematicPhase.Closed, c.Phase);
        Assert.Equal("close", view.Calls[^1]);
        Assert.False(c.Open);
    }

    /// <summary>
    /// <c>Update</c> S 005fb3e0 and <c>OnHide</c> S 005faee0: the kept speed 3; the fade-in's 1.5 s ramp from 1.5 · (3 − 1) + 1 = 4
    /// down, 1 when it ends, a speed the player sets meanwhile held through the pages and the end, phase 3's ramp from 1 up, and
    /// the kept speed set after the close.
    /// </summary>
    [Fact]
    public void TheSpeedRampsToOneAndBack()
    {
        var view = new View { Speed = 3f };
        var c = new Cinematic(view, k => Texts.GetValueOrDefault(k, k));
        c.Show(10);
        Assert.Equal(3f, c.SavedSpeed);
        Assert.Empty(view.Speeds);
        c.AddPage(new CinematicPage("A", "A_title", "1intro", MapPos.None));
        c.Update(0f);
        Assert.Equal(4f, view.Speed, 4);
        c.Update(0.5f);
        Assert.Equal(3f, view.Speed, 4);
        c.Update(0.5f);
        Assert.Equal(2f, view.Speed, 4);
        c.Update(0.6f);
        Assert.Equal(CinematicPhase.Playing, c.Phase);
        Assert.Equal(1f, view.Speed);
        int set = view.Speeds.Count;
        view.Speed = 2f;   // the speed command meanwhile
        c.Update(0.1f);
        c.Skip();
        c.Update(1.01f);
        c.Update(0.51f);
        Assert.Equal(CinematicPhase.RestoreSpeed, c.Phase);
        Assert.Equal(set, view.Speeds.Count);
        Assert.Equal(2f, view.Speed);
        c.Update(0.25f);
        Assert.Equal(1.5f, view.Speed, 4);
        c.Update(0.8f);
        Assert.False(c.Open);
        Assert.Equal((3f, view.Calls.Count), view.Speeds[^1]);
        Assert.Equal("close", view.Calls[^1]);
    }

    /// <summary>
    /// A cinematic started while one is open: the open one's kept speed is set again (<c>CloseAllDialogs</c> → <c>OnHide</c>) and
    /// kept by the new one.
    /// </summary>
    [Fact]
    public void ACinematicOverAnOpenOneKeepsTheFirstSpeed()
    {
        var view = new View { Speed = 2f };
        var c = new Cinematic(view, k => Texts.GetValueOrDefault(k, k));
        c.Show(10);
        c.Update(0.25f);
        Assert.Equal(2.25f, view.Speed, 4);
        c.Show(10);
        Assert.Equal(2f, c.SavedSpeed);
    }

    [Fact]
    public void SpaceAdvancesOnlyAfterHalfASecond()
    {
        var (c, _) = Started(0);
        c.Update(0.01f);
        c.Advance();
        c.Update(0.01f);
        Assert.Equal(1, c.CurrentPage);
        c.Update(0.3f);
        c.Update(0.3f);
        // page B now (1 s), shown 0 s ago: Space does nothing yet
        Assert.Equal(2, c.CurrentPage);
        c.Update(0.2f);
        c.Advance();
        c.Update(0.01f);
        Assert.Equal(CinematicPhase.Playing, c.Phase);
        c.Update(0.31f);
        c.Advance();
        c.Update(0.01f);
        Assert.Equal(CinematicPhase.Ending, c.Phase);
    }

    [Theory]
    [InlineData("[McDoyle:0]Text", "McDoyle", false, "Text")]
    [InlineData("[Moped:1]x", "Moped", true, "x")]
    [InlineData("No tag", "", false, "No tag")]
    public void SpeakerTags(string text, string name, bool flag, string rest)
    {
        var s = Cinematic.ParseSpeakerTag(ref text);
        Assert.Equal(name, s.Name);
        Assert.Equal(flag, s.Flag);
        Assert.Equal(rest, text);
    }
}
