using System.Text;
using System.Xml.Linq;
using Core.Game.Editing;
using Core.MapEditor;
using Core.MapEditor.Resize;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Tests.Simulation;

namespace Sadk.Tests.MapEditor;

/// <summary>
/// A map's C# script in the editor (docs/remake/map-editor.md §6.2): its files in the package and in their folder, the undo steps, the
/// template, Check map's rule, and the project beside the files.
/// </summary>
[Collection("harmony")]
public sealed class ScriptTests : IDisposable
{
    readonly string folder = Path.Combine(Path.GetTempPath(), "sadk-mapeditor-scripts-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(folder)) Directory.Delete(folder, true);
    }

    static MapScriptFile File(string name, string code) => new(name, Encoding.UTF8.GetBytes(code));

    static EditorSession Open(params MapScriptFile[] files) =>
        EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, MatchKit.Map("MP_2P_steinfjord") with { CodeFiles = files });

    static string Text(EditorSession s, string name) => Encoding.UTF8.GetString(s.Scripts.Single(f => f.Name == name).Code);

    [Fact]
    public void AnotherProgramsChangesComeInAndMakeTheMapUnsaved()
    {
        if (!MatchKit.Available) return;
        var s = Open(File("script/Start.cs", "one"));
        s.UseScriptFolder(folder, keep: false);
        Assert.Equal("one", System.IO.File.ReadAllText(Path.Combine(folder, "Start.cs")));
        Assert.Same(s.Scripts, s.ReadScriptFolder());
        Assert.False(s.History.Unsaved);

        System.IO.File.WriteAllText(Path.Combine(folder, "Start.cs"), "two");
        Directory.CreateDirectory(Path.Combine(folder, "obj"));
        System.IO.File.WriteAllText(Path.Combine(folder, "obj", "Made.cs"), "a build's");
        s.ReadScriptFolder();
        Assert.Equal("two", Text(s, "script/Start.cs"));
        Assert.Single(s.Scripts);
        Assert.True(s.History.Unsaved);
        s.History.MarkSaved();
        Assert.False(s.History.Unsaved);

        // a session of later knows by the note that the folder is the newer one
        Assert.True(ScriptFiles.ComesFrom(folder, [File("script/Start.cs", "one")]));
        Assert.False(ScriptFiles.ComesFrom(folder, [File("script/Start.cs", "another map's")]));
    }

    [Fact]
    public void AddingAndRemovingAFileIsUndoneWithWhatWasWrittenInItSince()
    {
        if (!MatchKit.Available) return;
        var s = Open();
        s.UseScriptFolder(folder, keep: false);
        s.PutScript(File("script/Start.cs", "one"));
        System.IO.File.WriteAllText(Path.Combine(folder, "Start.cs"), "two");
        s.History.Undo();
        Assert.Empty(s.Scripts);
        Assert.False(System.IO.File.Exists(Path.Combine(folder, "Start.cs")));
        s.History.Redo();
        Assert.Equal("two", Text(s, "script/Start.cs"));
        s.RemoveScript("script/Start.cs");
        Assert.Empty(s.Scripts);
        s.History.Undo();
        Assert.Equal("two", System.IO.File.ReadAllText(Path.Combine(folder, "Start.cs")));
    }

    [Fact]
    public void ThePackageHasTheSessionsFilesAndSaysSo()
    {
        if (!MatchKit.Available) return;
        var s = Open(File("script/Old.cs", "old"));
        s.PutScript(File("script/Start.cs", "new"));
        s.RemoveScript("script/Old.cs");
        var companions = s.WithScripts(new Dictionary<string, byte[]> { ["script/Old.cs"] = [1], ["script/x.lua"] = [2] });
        Assert.Equal(["script/Start.cs", "script/x.lua"], companions.Keys.Order(StringComparer.Ordinal));

        var map = EditorWorlds.ExportMap(s.World, s.Opened);
        var bytes = MapPackages.Build("valley", map, null, null, companions, null);
        Assert.Equal("csharp-1", (string?)MapFormats.Manifest(bytes)!.Attribute("scriptApi"));
        Directory.CreateDirectory(folder);
        System.IO.File.WriteAllBytes(Path.Combine(folder, "valley.sadkmap"), bytes);
        using var vfs = new Sadk.Engine.Assets.VirtualFileSystem();
        vfs.Mount(new EditorMaps.MapsLayer(EditorMaps.LayerName, folder));
        Assert.Equal("script/Start.cs", Assert.Single(MatchMaps.Load(vfs, MatchKit.Registry, EditorMaps.LogicalPath("valley")).CodeFiles).Name);

        // without the files the package says it no longer
        var without = MapPackages.Build("valley", map, null, null, new Dictionary<string, byte[]>(), new XElement("Map", new XAttribute("scriptApi", "csharp-1")));
        Assert.Null(MapFormats.Manifest(without)!.Attribute("scriptApi"));
        s.Format = MapFormat.Original;
        Assert.DoesNotContain("script/Start.cs", s.WithScripts(companions).Keys);
    }

    [Fact]
    public void TheTemplateCompilesWithoutAWarningAndItsQuestIsWon()
    {
        if (!MatchKit.Available) return;
        foreach (string[] points in new[] { Array.Empty<string>(), ["the \"old\" bridge", "ford"] })
            Assert.Empty(MatchKit.MapCode.Check("3 valleys", [File("script/Start.cs", ScriptFiles.Template("3 valleys", points)), File("script/Waves.cs", ScriptFiles.Empty("Waves"))]));
        var map = MatchKit.Map("MP_2P_steinfjord") with { CodeFiles = [File("script/Start.cs", ScriptFiles.Template("steinfjord", []))] };
        var world = new World(MatchKit.Catalog(), MatchKit.WithoutComputers(map),
            new WorldInputs(MatchKit.Registry, map.Map, map.ScriptSource(MatchKit.Vfs, MatchKit.ScriptSupport, runCode: true)));
        var won = MatchKit.GameSpeedHost(world).Step(3050).Records.SelectMany(r => r.Events.ToArray()).OfType<MatchDecided>().ToList();
        Assert.Empty(world.System<Core.Game.MapScript.MapScriptSystem>().Reports);
        Assert.Single(won);
    }

    [Fact]
    public void CheckMapListsTheCompilersErrorsAndTheIdleLuaScript()
    {
        if (!MatchKit.Available) return;
        var s = Open();
        var input = new MapCheckInput(s.World, s.Opened, MatchKit.Registry)
        {
            Name = "valley", ScriptBuild = MatchKit.MapCode, Scripts = [File("script/Start.cs", "class A : MapScript { int x = \"\"; }")],
            Package = MapPackages.Build("valley", EditorWorlds.ExportMap(s.World, s.Opened), null, null, new Dictionary<string, byte[]> { ["script/valley.lua"] = [32] }, null),
        };
        var found = ScriptChecks.Run(input).ToList();
        Assert.Contains(found, p => p.Level == ProblemLevel.Error && p.Text.StartsWith("script/Start.cs(1,", StringComparison.Ordinal));
        Assert.Contains(found, p => p.Level == ProblemLevel.Warning && p.Text.Contains("Lua", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(ScriptChecks.Run(input with { Scripts = [] }));
    }

    [Fact]
    public void ResizeMapWarnsOfCellsByNumber()
    {
        if (!MatchKit.Available) return;
        var s = Open(File("script/Start.cs", "// new MapPos(1, 2)\nint n = Math.Max(3, 4);\nvar at = Place(\"bridge\");"));
        Assert.Empty(MapResize.ScriptNotes(s.Loaded, s.Scripts));
        s.PutScript(File("script/Start.cs", "var at = new MapPos(55, 17);"));
        Assert.Single(MapResize.ScriptNotes(s.Loaded, s.Scripts));
    }

    [Fact]
    public void AMapOfAnotherSizeKeepsTheFilesAndTheirFolder()
    {
        if (!MatchKit.Available) return;
        var s = Open(File("script/Old.cs", "old"));
        s.UseScriptFolder(folder, keep: false);
        s.PutScript(File("script/Start.cs", "one"));
        var resized = MapResize.Run(s, new ResizePlan(115, 115, 125, 125), MatchKit.Catalog(), MatchKit.Registry).Session;
        Assert.Equal(folder, resized.ScriptFolder);
        Assert.Equal(2, resized.Scripts.Count);
        // an Undo of a step made before the resize
        s.History.Undo();
        Assert.Equal("script/Old.cs", Assert.Single(resized.ReadScriptFolder()).Name);
    }

    [Fact]
    public void WhatTheAuthorWroteIsTheirOwnAndWhatCameWithTheMapIsNot()
    {
        if (!MatchKit.Available) return;
        var theirs = File("script/Start.cs", "somebody else's");
        var s = Open(theirs);
        s.UseScriptFolder(folder, keep: false);
        s.PutScript(File("script/Waves.cs", "mine"));
        Assert.False(s.CodeTrust.Covers(Brings(s.Scripts)));
        System.IO.File.WriteAllText(Path.Combine(folder, "Start.cs"), "mine too");
        s.ReadScriptFolder();
        Assert.True(s.CodeTrust.Covers(Brings(s.Scripts)));
        Assert.False(s.CodeTrust.Covers(Brings([theirs])));

        static MapBrings Brings(IReadOnlyList<MapScriptFile> scripts) => MapBrings.Read("maps/valley.sadkmap", "valley", new Dictionary<string, byte[]>(), null, scripts);
    }

    [Fact]
    public void AMapOfAnotherSizeKeepsItsModsAndItsAuthorsOwnCode()
    {
        if (!MatchKit.Available) return;
        var s = Open(File("script/Start.cs", "one"));
        s.SetMods(MapMods.None.Require("well", VersionRange.Parse("^1.2")));
        s.PutScript(File("script/Start.cs", "two"));
        var resized = MapResize.Run(s, new ResizePlan(115, 115, 125, 125), MatchKit.Catalog(), MatchKit.Registry).Session;
        Assert.True(resized.Mods.Same(s.Mods));
        Assert.Single(resized.Mods.Rows);
        Assert.Same(s.CodeTrust, resized.CodeTrust);
    }

    // a map's name comes from its file: the script folder, its project and the package are named after it
    [Theory]
    [InlineData("../../elsewhere", ".._.._elsewhere")]
    [InlineData("..", "MP_2P_steinfjord")]
    [InlineData("C:/x", "C__x")]
    public void AMapsNameLeadsOutOfNoFolder(string inTheMap, string name)
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        map.Map.Info.Name = inTheMap;
        var s = EditorSession.Open(MatchKit.Catalog(), MatchKit.Registry, map);
        Assert.Equal(name, s.Name);
    }

    [Fact]
    public void TheProjectHasWhatAScriptIsCompiledWith()
    {
        if (!MatchKit.Available) return;
        Directory.CreateDirectory(folder);
        var project = XDocument.Load(MatchKit.MapCode.WriteProject(folder, "valley")).Root!;
        Assert.Contains(project.Descendants("Using"), u => (string?)u.Attribute("Include") == "Core.Game.MapScript");
        foreach (var name in new[] { "Sadk.Engine", "Sadk.Simulation" })
            Assert.True(System.IO.File.Exists((string?)project.Descendants("Reference").Single(r => (string?)r.Attribute("Include") == name).Attribute("HintPath")));
    }

    [Theory]
    [InlineData("waves", "script/waves.cs")]
    [InlineData("waves.cs", "script/waves.cs")]
    [InlineData("a/b", "script/a_b.cs")]
    [InlineData(" ", null)]
    [InlineData(".cs", null)]
    public void AFileNameIsMadeFit(string text, string? name) => Assert.Equal(name, ScriptFiles.NameOf(text));
}
