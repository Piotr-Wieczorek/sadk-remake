using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// The animals of <c>animals.xml</c> by element name.
    /// </summary>
    public Dictionary<string, AnimalGfx> Animals { get; } = new(StringComparer.Ordinal);

    /// <summary>
    /// <c>animals.xml</c>: one element per animal.
    /// </summary>
    void ReadAnimals(XDocument an)
    {
        foreach (var e in an.Root!.Elements())
            Animals[e.Name.LocalName] = new AnimalGfx
            {
                Name = e.Name.LocalName, Model = e.Attribute("model")?.Value, Mesh = e.Attribute("mesh")?.Value,
                Scale = Opt(e, "scale"),
                Animations = e.Descendants("Animation").Select(a => (a.Attribute("name")?.Value ?? "", a.Attribute("filename")?.Value ?? "")).ToList(),
            };
    }
}

/// <summary>
/// One animal of <c>animals.xml</c>: its model or mesh, scale and animation clips.
/// </summary>
public sealed class AnimalGfx
{
    /// <summary>
    /// The element's name.
    /// </summary>
    public string Name = "";

    /// <summary>
    /// The <c>model</c> and <c>mesh</c> references; null when absent.
    /// </summary>
    public string? Model, Mesh;

    /// <summary>
    /// The <c>scale</c>; null when absent.
    /// </summary>
    public float? Scale;

    /// <summary>
    /// The <c>&lt;Animation&gt;</c>s: clip name and file.
    /// </summary>
    public List<(string Name, string File)> Animations = new();
}
