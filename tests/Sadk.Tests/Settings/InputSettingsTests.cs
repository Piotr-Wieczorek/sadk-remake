using System.Xml.Linq;
using Godot;
using Sadk.Engine;
using Sadk.Presentation.Settings;

namespace Sadk.Tests.Settings;

/// <summary>
/// The player's key and mouse bindings in <c>settings.xml &lt;Input&gt;</c>: every binding through the file and back,
/// what the file has that this version does not know kept, wrong names reported and left out.
/// </summary>
public sealed class InputSettingsTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "sadk-input-" + Guid.NewGuid().ToString("N"));

    public InputSettingsTests() => Directory.CreateDirectory(dir);

    public void Dispose() => Directory.Delete(dir, recursive: true);

    string FilePath => Path.Combine(dir, GameFolderSettings.FileName);

    [Fact]
    public void ASettingsFileOfAnyNameIsReadAndWrittenWhereItIs()
    {
        // the game's --settings=<file>: another folder's settings, under any name
        var path = Path.Combine(dir, "elsewhere", "my-settings.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "<Settings><Conversion folder=\"C:\\games\\conversion\" /></Settings>");
        var file = GameFolderSettings.LoadFile(path);
        Assert.Equal(path, file.Path);
        Assert.Equal(@"C:\games\conversion", file.ConversionFolder);
        file.ConversionFolder = "D:\\other";
        Assert.True(file.TrySave());
        Assert.Equal("D:\\other", GameFolderSettings.LoadFile(path).ConversionFolder);
        Assert.False(File.Exists(FilePath));
    }

    [Fact]
    public void EveryBindingGoesThroughTheFileAndBack()
    {
        var file = GameFolderSettings.Load(dir);
        var input = new InputSettings();
        file.Bind(input);
        input.Set("engine.camera.forward", new[] { InputBinding.OfKey(Key.W), InputBinding.OfKey(Key.Up) });
        input.Set("engine.camera.zoom_in", new[] { InputBinding.OfMouse(MouseButton.WheelUp), InputBinding.OfKey(Key.KpAdd) with { Ctrl = true, Shift = true } });
        input.Set("mymod.typed", new[] { InputBinding.OfKey(Key.Z, physical: false) with { Alt = true, Meta = true } });
        input.Set("mymod.unbound", Array.Empty<InputBinding>());
        Assert.True(file.TrySave());

        var again = GameFolderSettings.Load(dir);
        var read = new InputSettings();
        again.Bind(read);
        Assert.Empty(again.Problems);
        Assert.Equal(input.Actions, read.Actions);
        foreach (var action in input.Actions) Assert.Equal(input.Of(action), read.Of(action));
        Assert.Empty(read.Of("mymod.unbound")!);
        Assert.Null(read.Of("nothing"));
    }

    [Fact]
    public void WhatThisVersionDoesNotKnowIsKept()
    {
        File.WriteAllText(FilePath, """
            <Settings>
              <Input future="1">
                <Action name="engine.camera.forward"><Joy axis="1"/><Key code="W"/></Action>
                <Note>from a newer version</Note>
              </Input>
            </Settings>
            """);
        var file = GameFolderSettings.Load(dir);
        var input = new InputSettings();
        file.Bind(input);
        Assert.Empty(file.Problems);
        Assert.Equal(new[] { "Joy", "Key" }, input.Of("engine.camera.forward")!.Select(b => b.Kind));
        input.Set("engine.camera.back", new[] { InputBinding.OfKey(Key.S) });
        Assert.True(file.TrySave());
        var saved = XDocument.Load(FilePath).Root!.Element("Input")!;
        Assert.Equal("1", (string?)saved.Attribute("future"));
        Assert.NotNull(saved.Element("Note"));
        var forward = saved.Elements("Action").Single(a => (string?)a.Attribute("name") == "engine.camera.forward");
        Assert.Equal("1", (string?)forward.Element("Joy")!.Attribute("axis"));
        Assert.Equal("W", (string?)forward.Element("Key")!.Attribute("code"));
        Assert.Single(saved.Elements("Action"), a => (string?)a.Attribute("name") == "engine.camera.back");
    }

    [Fact]
    public void WrongNamesAreReportedAndLeftOut()
    {
        File.WriteAllText(FilePath, """
            <Settings>
              <Input>
                <Action name="engine.camera.left"><Key code="NoSuchKey"/><Key code="65"/><Key code="A"/></Action>
                <Action name="engine.camera.drag"><Mouse button="Middle Finger"/></Action>
                <Action><Key code="B"/></Action>
              </Input>
            </Settings>
            """);
        var file = GameFolderSettings.Load(dir);
        var input = new InputSettings();
        file.Bind(input);
        Assert.Equal(4, file.Problems.Count);
        Assert.Contains(file.Problems, p => p.Contains("NoSuchKey") && p.Contains("engine.camera.left"));
        Assert.Contains(file.Problems, p => p.Contains("\"65\""));
        Assert.Contains(file.Problems, p => p.Contains("Middle Finger"));
        Assert.Contains(file.Problems, p => p.Contains("without a name"));
        Assert.Equal(new[] { InputBinding.OfKey(Key.A) }, input.Of("engine.camera.left"));
        Assert.Empty(input.Of("engine.camera.drag")!);
    }
}
