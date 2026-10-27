using System.Xml.Linq;

namespace Sadk.Formats.Settings;

public sealed partial class GameSettings
{
    /// <summary>
    /// <c>settings\buildings.xml</c> (BuildingDesc::LoadFromXml S 006d3880, rendering.md §3.9): the types by name and the root's
    /// colour map, variation count (1 without the attribute, S 008819d0) and LOD defaults.
    /// </summary>
    public Dictionary<string, BuildingGfx> Buildings { get; } = new(StringComparer.Ordinal);
    /// <summary>
    /// The root's <c>colorMap</c>; the code's default without it (<see cref="DefaultBuildingColorMap"/>, rendering.md §3.9).
    /// </summary>
    public string BuildingColorMap = DefaultBuildingColorMap;

    /// <summary>
    /// The colour map of the buildings when <c>buildings.xml</c>'s root has no <c>colorMap</c>: the exe's literal at
    /// S 007f9070, which <c>Scene_LoadBuildingsXml</c> takes at S 006822a1 [known].
    /// </summary>
    public const string DefaultBuildingColorMap = @"[data]\buildings\colors.tga";

    /// <summary>
    /// The root's <c>numVariations</c>; 1 without it (S 008819d0).
    /// </summary>
    public int BuildingVariations = 1;

    /// <summary>
    /// The root's <c>lodBias</c> and <c>lodScale</c>, the defaults of every building (BuildingDesc::ctor S 006a0990); null
    /// when absent.
    /// </summary>
    public float? BuildingLodBias, BuildingLodScale;

    /// <summary>
    /// <c>buildings.xml</c>: the root's defaults and one <c>&lt;Building&gt;</c> per type.
    /// </summary>
    void ReadBuildings(XDocument bx)
    {
        if (bx.Descendants("Buildings").FirstOrDefault() is { } broot)
        {
            BuildingColorMap = broot.Attribute("colorMap")?.Value ?? BuildingColorMap;
            BuildingVariations = (int)Num(broot, "numVariations", 1);
            BuildingLodBias = Opt(broot, "lodBias"); BuildingLodScale = Opt(broot, "lodScale");
            foreach (var b in broot.Elements("Building"))
            {
                var name = b.Attribute("name")?.Value;
                if (name is null || b.Attribute("mesh")?.Value is not { } mesh) continue;
                Buildings.TryAdd(name, new BuildingGfx
                {
                    Name = name, Mesh = mesh, Frame = b.Attribute("frame")?.Value,
                    Heading = Num(b, "heading", -30),                          // BuildingDesc::ctor S 006a0990
                    DoorOpen = b.Element("DoorOpen")?.Attribute("file")?.Value, DoorClose = b.Element("DoorClose")?.Attribute("file")?.Value,
                    Working = b.Element("Working")?.Attribute("file")?.Value,
                });
            }
        }
    }
}

/// <summary>
/// One <c>&lt;Building&gt;</c> of <c>buildings.xml</c> (<c>BuildingDesc::LoadFromXml</c> S 006d3880): its mesh, frame and the
/// door and working animations.
/// </summary>
public sealed class BuildingGfx
{
    /// <summary>
    /// The type's name and its mesh.
    /// </summary>
    public string Name = "", Mesh = "";

    /// <summary>
    /// The <c>frame</c> and the files of <c>&lt;DoorOpen&gt;</c>, <c>&lt;DoorClose&gt;</c> and <c>&lt;Working&gt;</c>; null when absent.
    /// </summary>
    public string? Frame, DoorOpen, DoorClose, Working;

    /// <summary>
    /// <c>heading</c> in degrees; -30 when absent (<c>BuildingDesc::ctor</c> S 006a0990).
    /// </summary>
    public float Heading = -30;
}
