using System.Reflection;
using System.Xml.Linq;
using Sadk.Presentation.Audio;

namespace Sadk.Tests.Audio;

/// <summary>
/// The interface's sounds by role (<see cref="UiSounds"/>, core.game's <c>audio/ui.xml</c>): the base document names the sound of
/// every role the code plays, each the original's code constant, and the reader's rules.
/// </summary>
public sealed class UiSoundRolesTests
{
    static string Repo([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", ".."));

    [Fact]
    public void TheBaseDocumentNamesTheOriginalsSoundOfEveryRole()
    {
        var roles = AudioService.ReadUiRoles(XDocument.Load(Path.Combine(Repo(), "src", "Base", "core.game", "assets", "audio", "ui.xml")));
        var constants = typeof(UiSounds).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string)).ToDictionary(f => f.Name, f => (string)f.GetRawConstantValue()!);
        // the names of the original's code (UiResourceManager::PlaySoundByName S 00494180 and its callers)
        var original = new Dictionary<string, string>
        {
            ["Click"] = "uiClick0", ["IconClick"] = "uiClick1", ["Dialog"] = "uiDialog0", ["Cancel"] = "uiCancel",
            ["Remove"] = "uiRemove", ["Key"] = "uiKey0", ["Message1"] = "uiMessage1", ["Message0"] = "uiMessage0",
        };
        Assert.Equal(original.Keys.Order(), constants.Keys.Order());
        foreach (var (name, role) in constants) Assert.Equal(original[name], roles[role]);
        Assert.Equal(constants.Count, roles.Count);
    }

    [Fact]
    public void TheLaterOfTwoRolesWinsAndAnEmptySoundSilences()
    {
        var roles = AudioService.ReadUiRoles(XDocument.Parse(
            """<UiSounds><Sound role="click" sound="a"/><Sound role="click" sound="b"/><Sound role="key" sound=""/><Sound sound="c"/><Sound role="dialog"/></UiSounds>"""));
        Assert.Equal(new Dictionary<string, string> { ["click"] = "b", ["key"] = "", ["dialog"] = "" }, roles);
        Assert.Empty(AudioService.ReadUiRoles(null));
    }
}
