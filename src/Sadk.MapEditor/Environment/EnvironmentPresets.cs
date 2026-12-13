using System.Xml.Linq;
using Core.MapEditor.Dialogs;
using Sadk.Engine;
using Sadk.Formats.Settings;

namespace Core.MapEditor;

/// <summary>
/// The environment dialog's presets from the original's own form (docs/remake/map-editor.md §3.3): a map's <c>.bin</c> sidecar
/// (<see cref="EnvData.ParseBin"/>, <c>MapEnvData::LoadBin</c> S 006aea80) in <c>mapeditor/presets/environment/</c> is a preset
/// of the map's own values, named by its file. core.mapeditor ships DnG-AdK-Mapedit's 25 environment presets so (its
/// <c>Environment presets/*.bin</c>, public domain): data files, read as the original reads a map's environment. [known]
/// DnG-AdK-Mapedit labels the second and third colour of each component light and ambient; the original's reader
/// (<c>EnvData::Load</c> S 006ae220) takes them as ambient and light, and the presets' values (the second the darker) fit the
/// original's reading, so they are read as the original reads them. A map maker drops further <c>.bin</c> files (any map's) into
/// the user's folder of the kind.
/// </summary>
[ModApi(Since = "0.3")]
public static class EnvironmentPresets
{
    /// <summary>
    /// The presets' kind (<see cref="EditorPresets"/>).
    /// </summary>
    public const string Kind = "environment";

    /// <summary>
    /// A preset's body from a <c>.bin</c>'s bytes: the environment's element (its zones left out), or null when the bytes are
    /// too short.
    /// </summary>
    public static XElement? FromBin(byte[] bytes)
    {
        if (EnvData.ParseBin(bytes) is not { } env) return null;
        env.Spheres.Clear();
        return env.ToXml();
    }
}
