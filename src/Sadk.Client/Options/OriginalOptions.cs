using Sadk.Engine.Settings;
using Sadk.Engine.Mods;
using Sadk.Presentation.Rendering;
using Sadk.Presentation.Lobby;
using Sadk.Presentation.Settings;

namespace Core.Game.Rendering.Options;

/// <summary>
/// The settings the original's 27 option controls read and write (<c>nMenu::OptionsPanel</c>, frontend-screens.md §3.7): the
/// engine's sections that stand for the original's scene settings (<c>S2CG::Settings</c>, app-shell.md §2.7), its sound system,
/// its window and its network line, and core.game's user settings for the user profile's game options (app-shell.md §2.6;
/// <see cref="CoreGameSettings"/>).
/// </summary>
public sealed class OptionTargets
{
    public RenderSettings Render { get; init; } = RenderSettings.Current;
    public WindowSettings Window { get; init; } = WindowSettings.Current;
    public AudioSettings Audio { get; init; } = AudioSettings.Current;
    public NetworkSettings Network { get; init; } = NetworkSettings.Current;
    public InterfaceSettings Interface { get; init; } = InterfaceSettings.Current;

    /// <summary>
    /// A release's updates (the remake's, no control of the original's).
    /// </summary>
    public UpdateSettings Update { get; init; } = UpdateSettings.Current;

    /// <summary>
    /// The object a registered section's controls change: this target's own for a section it names (a test's), else the
    /// registered one (<see cref="SettingsSectionEntry.Section"/>).
    /// </summary>
    public SettingsSection SectionOf(SettingsSectionEntry entry) => entry.Section switch
    {
        RenderSettings => Render,
        WindowSettings => Window,
        AudioSettings => Audio,
        NetworkSettings => Network,
        InterfaceSettings => Interface,
        UpdateSettings => Update,
        var other => other,
    };

    /// <summary>
    /// core.game's user settings (<see cref="CoreGameSettings"/>).
    /// </summary>
    public ModSettings User { get; init; } = CoreGameSettings.Values;

    /// <summary>
    /// The 3D lobby exists (<c>Lobby_GetInstance</c> not null). The remake has none, so the lobby options stay disabled.
    /// </summary>
    public bool LobbyExists { get; init; }

    /// <summary>
    /// The display's current size (<c>GraphicDevice +0xa8</c>): the window's size, or the screen's in a full screen.
    /// </summary>
    public (int Width, int Height) DisplaySize { get; init; }
}

/// <summary>
/// What a control shows after <see cref="OriginalOptions.Load"/>: an entry of a combo box, a slider value, or nothing (the
/// selection is left as the layout or the list gives it).
/// </summary>
public readonly record struct OptionShown(int? Index, float? Value, bool? Enabled = null)
{
    public static OptionShown Leave(bool? enabled = null) => new(null, null, enabled);
    public static OptionShown Entry(int index, bool? enabled = null) => new(index, null, enabled);
    public static OptionShown Slider(float value) => new(null, value);
}

/// <summary>
/// The original's options as rules without Godot: the name table, the value mappings of its combo boxes and its two switches,
/// <c>ApplyOptionValue</c> S 005e5bd0 (a control changed: its setting written at once) and <c>LoadOptionValue</c> S 005e55b0 (the
/// setting shown in its control), each bound to the remake's setting that does what the original's does
/// (<see cref="OptionTargets"/>).
/// <para>
/// Deviation from the original (a quirk of its menu that only hurts the player, fixed outright; S 005e55b0 cases 16 to 20): the
/// original shows a slider's value with <c>Slider2::SetValue(v, notify = true)</c>, and the notification runs the apply path, so
/// opening the panel wrote the snapped value back (the music's 0.3 became 0.333, the scroll speed's 0.25 became 0.222) and set
/// the effects to the ambience's volume (<c>effectVol</c> shows the average of categories 0 and 3, then category 0, and applies
/// to both). The remake shows without writing; <c>effectVol</c> shows the effects' volume (category 3).
/// </para>
/// </summary>
public static class OriginalOptions
{
    /// <summary>
    /// The number of options (the loop of <c>BindOptionControls</c> S 005e6780).
    /// </summary>
    public const int Count = 27;

    /// <summary>
    /// The controls' names by option number (<c>g_OptionKeyNames</c> S 0087ef48, filled by S 007c7570).
    /// </summary>
    public static IReadOnlyList<string> Names { get; } = new[]
    {
        "cVideoMode", "cDisplayMode", "cGroundDetail", "cShadowQuality", "cShadowDetail", "cMirrorStrength", "cMirrorQuality",
        "cObjectDetails", "cDetail", "cTextureQuality", "cLobbyShadowQuality", "cLobbyMirrorQuality", "cLobbyShaderDetail",
        "cLobbyTextureQuality", "cLobbyObjectDetails", "cLobbyInvertMouse", "masterVol", "musicVol", "effectVol", "interfaceVol",
        "sScrollSpeed", "cBorderScrolling", "cSmartCursor", "cFreeCamera", "cInvertScrolling", "cAutosave", "cConnectionType",
    };

    public const int VideoMode = 0, DisplayMode = 1, GroundDetail = 2, ShadowQuality = 3, ShadowDetail = 4, MirrorStrength = 5,
        MirrorQuality = 6, ObjectDetails = 7, Detail = 8, TextureQuality = 9, LobbyShadowQuality = 10, LobbyMirrorQuality = 11,
        LobbyShaderDetail = 12, LobbyTextureQuality = 13, LobbyObjectDetails = 14, LobbyInvertMouse = 15, MasterVolume = 16,
        MusicVolume = 17, EffectVolume = 18, InterfaceVolume = 19, ScrollSpeed = 20, BorderScrolling = 21, SmartCursor = 22,
        FreeCamera = 23, InvertScrolling = 24, Autosave = 25, ConnectionType = 26;

    /// <summary>
    /// The option is a slider (<c>Slider2</c>, kind 2); every other is a combo box (<c>ComboBoxNew</c>, kind 0x13).
    /// </summary>
    public static bool IsSlider(int option) => option is >= MasterVolume and <= ScrollSpeed;

    /// <summary>
    /// The lobby's options 10..15: disabled without a lobby (S 005e5830..005e58e8).
    /// </summary>
    public static bool IsLobby(int option) => option is >= LobbyShadowQuality and <= LobbyInvertMouse;

    // ── the combo boxes' value mapping ──

    /// <summary>
    /// <c>OptionsPanel_GetComboFraction</c> S 005e5560: the selected index over the entry count less one, in single precision; the
    /// count less one converted as an unsigned number (no entries: 2³² − 1).
    /// </summary>
    public static float ComboFraction(int selected, int count)
    {
        float d = count - 1;
        if (count - 1 < 0) d += 4294967296f;
        return selected / d;
    }

    /// <summary>
    /// <c>OptionsPanel_SelectComboByFraction</c> S 005e54d0 (disassembly): with <c>k = count − 1</c> as a float, the index
    /// <c>trunc((fraction + (1/k as a float) · 0.5) · k)</c> (FPU in chop mode around the 64-bit <c>FISTP</c>), its low 32 bits
    /// compared unsigned with <c>k</c> and limited to it, so a negative result selects the last entry.
    /// </summary>
    public static int ComboIndex(float fraction, int count)
    {
        uint k = unchecked((uint)(count - 1));
        float kf = count - 1;
        if (count - 1 < 0) kf += 4294967296f;
        float inverse = 1f / kf;
        double product = ((double)inverse * 0.5 + fraction) * kf;
        long chopped = (long)Math.Truncate(product);
        uint index = unchecked((uint)chopped);
        if (index >= k) index = k;
        return unchecked((int)index);
    }

    /// <summary>
    /// The mirror quality an entry stores: <c>fraction · 0.75 + 0.25</c> (S 005e5bd0 case 6).
    /// </summary>
    public static float MirrorQualityOf(float fraction) => fraction * 0.75f + 0.25f;

    /// <summary>
    /// The fraction a mirror quality shows: <c>(v − 0.25) / 0.75</c> (S 005e55b0 case 6, single precision).
    /// </summary>
    public static float MirrorQualityFraction(float quality) => (quality - 0.25f) / 0.75f;

    /// <summary>
    /// The original's shadow level of a shadow detail: <c>trunc(v · 6 + 0.5)</c> (<c>Scene::UpdateDetailFlagsAndTime</c> S 0067f6b0).
    /// </summary>
    public static int ShadowLevelOf(float shadowDetail) => GraphicsPresets.ShadowLevelOf(shadowDetail);

    /// <summary>
    /// The reflection detail level of a mirror strength: <c>trunc(v · 4 + 0.5)</c> (S 0067f6b0).
    /// </summary>
    public static int ReflectionDetailOf(float mirrorStrength) => GraphicsPresets.ReflectionDetailOf(mirrorStrength);

    /// <summary>
    /// The shadow map of a shadow quality: <c>level = trunc(q · 4)</c> limited to 0..4, no map at 0, else <c>128 &lt;&lt; level</c>
    /// pixels (<c>ShadowManager::SetQuality</c> S 00769600).
    /// </summary>
    public static int ShadowMapOf(float shadowQuality) => GraphicsPresets.ShadowMapOf(shadowQuality);

    /// <summary>
    /// The shadow quality a shadow map stands for, the inverse of <see cref="ShadowMapOf"/>: 0 without shadows, else its level
    /// (<c>log2(size / 128)</c>) over 4; a map larger than the original's 2048 counts as more than 1.
    /// </summary>
    public static float ShadowQualityOf(bool shadows, int mapSize)
    {
        if (!shadows || mapSize < 256) return 0f;
        return MathF.Log2(mapSize / 128f) / 4f;
    }

    /// <summary>
    /// The autosave interval an entry stores: <c>atol(entry text) · 60</c> seconds, the text as shown (translated; S 005e5bd0
    /// case 25).
    /// </summary>
    public static int AutosaveSecondsOf(string shownText) => unchecked(CrtNumbers.Atol(shownText) * 60);

    /// <summary>
    /// The entry an autosave interval shows: the first whose text's number is <c>interval / 60</c> (integer division), or
    /// null (the selection stays; S 005e55b0 case 25).
    /// </summary>
    public static int? AutosaveEntry(int seconds, IReadOnlyList<string> shownTexts)
    {
        for (int i = 0; i < shownTexts.Count; i++)
            if (CrtNumbers.Atol(shownTexts[i]) == seconds / 60) return i;
        return null;
    }

    /// <summary>
    /// The video modes the original lists (<c>FillVideoModeCombo</c> S 005e64b0 with <c>EnumerateDisplayModes</c> S 004da9d0):
    /// the sizes not smaller than the minimum in both directions, each once, in the given order; their texts
    /// <c>&lt;width&gt;x&lt;height&gt;</c>.
    /// </summary>
    public static IReadOnlyList<(int Width, int Height)> VideoModes(IEnumerable<(int Width, int Height)> sizes, int minWidth, int minHeight) =>
        sizes.Where(s => s.Width >= minWidth && s.Height >= minHeight).Distinct().ToList();

    public static string VideoModeText(int width, int height) => $"{width}x{height}";

    /// <summary>
    /// The video mode list's entries and the entry chosen after the fill and the load: <c>FillVideoModeCombo</c> S 005e64b0 lists
    /// the modes and chooses the one equal to the current size, else appends an entry for the current size (not to the mode
    /// list) and chooses it; then <c>LoadOptionValue</c> S 005e55b0 case 0 chooses the first mode of the current <b>width</b> (with
    /// a height that is not 0), which can be another mode of that width.
    /// </summary>
    public static (IReadOnlyList<string> Entries, int Selected) VideoModeEntries(IReadOnlyList<(int Width, int Height)> modes, (int Width, int Height) current)
    {
        var entries = modes.Select(m => VideoModeText(m.Width, m.Height)).ToList();
        int selected = -1;
        for (int i = 0; i < modes.Count; i++)
            if (modes[i] == current) selected = i;
        if (selected < 0)
        {
            entries.Add(VideoModeText(current.Width, current.Height));
            selected = entries.Count - 1;
        }
        for (int i = 0; i < modes.Count; i++)
            if (modes[i].Width == current.Width && current.Height != 0 && modes[i].Height != 0)
            {
                selected = i;
                break;
            }
        return (entries, selected);
    }

    // ── ApplyOptionValue and LoadOptionValue ──

    // the player chose the settings an original control writes (the file keeps them even at their defaults), then the change
    static void Chosen(SettingsSection section, params string[] properties)
    {
        foreach (var p in properties) section.Choose(p);
        section.NotifyChanged();
    }

    /// <summary>
    /// <c>ApplyOptionValue</c> S 005e5bd0: option <paramref name="option"/>'s control changed to entry <paramref name="index"/> of
    /// <paramref name="count"/> (a combo box) or to <paramref name="value"/> (a slider); its setting is written and announced.
    /// <paramref name="entryText"/> is the chosen entry's text as shown (the autosave reads its number);
    /// <paramref name="modes"/> the video modes (option 0). The lobby's options 10..15 write the user profile's value only (no
    /// lobby to tell, the setter at its slot +0x24 / +0x1c is skipped as the original skips it without one).
    /// </summary>
    public static void Apply(int option, OptionTargets t, int index = -1, int count = 0, float value = 0f, string entryText = "",
                             IReadOnlyList<(int Width, int Height)>? modes = null)
    {
        float fraction = IsSlider(option) ? value : ComboFraction(index, count);
        switch (option)
        {
            case VideoMode:
                // the size of the chosen mode (an appended current size has no mode: nothing, the original reads past its list)
                if (modes is not null && index >= 0 && index < modes.Count)
                {
                    (t.Window.Width, t.Window.Height) = modes[index];
                    Chosen(t.Window, nameof(WindowSettings.Width), nameof(WindowSettings.Height));
                }
                break;
            case DisplayMode:
                // bool = (index == 1), the windowed flag; the setter runs only when it differs
                bool windowed = index == 1;
                if (windowed != (t.Window.Mode == WindowMode.Windowed))
                {
                    t.Window.Mode = windowed ? WindowMode.Windowed : WindowMode.Fullscreen;
                    Chosen(t.Window, nameof(WindowSettings.Mode));
                }
                break;
            case GroundDetail:
                t.Render.GroundDetail = Math.Clamp(fraction, 0f, 1f);
                t.Render.NotifyChanged();
                break;
            case ShadowQuality:
            {
                int map = ShadowMapOf(Math.Clamp(fraction, 0f, 1f));
                t.Render.Shadows = map > 0;
                if (map > 0) t.Render.ShadowMapSize = map;
                t.Render.NotifyChanged();
                break;
            }
            case ShadowDetail:
                t.Render.ShadowQuality = ShadowLevelOf(Math.Clamp(fraction, 0f, 1f));
                t.Render.NotifyChanged();
                break;
            case MirrorStrength:
                t.Render.ReflectionDetail = ReflectionDetailOf(Math.Clamp(fraction, 0f, 1f));
                t.Render.NotifyChanged();
                break;
            case MirrorQuality:
                t.Render.MirrorQuality = Math.Clamp(MirrorQualityOf(fraction), 0f, 1f);
                t.Render.NotifyChanged();
                break;
            case ObjectDetails:
                // stored without a clamp (S 00695ed0); at 1 the distance switch keeps part 0 everywhere, the remake's Part0, which
                // the entry sets; below, the switch by distance follows the value
                if (fraction >= 1f) t.Render.BuildingLod = BuildingLodMode.Part0;
                else
                {
                    t.Render.ObjectDetails = fraction;
                    if (t.Render.BuildingLod == BuildingLodMode.Part0) t.Render.BuildingLod = BuildingLodMode.ByDistance;
                }
                t.Render.NotifyChanged();
                break;
            case Detail:
                // stored without a clamp (S 00695eb0)
                t.Render.Detail = fraction;
                t.Render.NotifyChanged();
                break;
            case TextureQuality:
                t.Render.TextureQuality = Math.Clamp(fraction, 0f, 1f);
                t.Render.NotifyChanged();
                break;
            // the lobby's graphics options are the game's settings in the remake (Sadk.Presentation.Lobby.LobbyGraphics; the
            // maintainer, 2026-11-21: one set for the match and the lobby): each writes what its counterpart of the match writes
            case LobbyShadowQuality: Apply(ShadowQuality, t, index, count); break;
            case LobbyMirrorQuality:
                if (index == 0) t.Render.Reflections = ReflectionMode.Off;
                else if (t.Render.Reflections == ReflectionMode.Off) t.Render.Reflections = ReflectionMode.Planar;
                t.Render.NotifyChanged();
                break;
            case LobbyShaderDetail:
                t.Render.PixelLight = index >= 1;
                t.Render.NotifyChanged();
                break;
            case LobbyTextureQuality: Apply(TextureQuality, t, index, count); break;
            case LobbyObjectDetails: Apply(ObjectDetails, t, index, count); break;
            case LobbyInvertMouse: SetUser(t, CoreGameSettings.LobbyInvertMouse, index == 1); break;
            case MasterVolume:
                t.Audio.Master = value;
                Chosen(t.Audio, nameof(AudioSettings.Master));
                break;
            case MusicVolume:
                t.Audio.Music = value;
                Chosen(t.Audio, nameof(AudioSettings.Music));
                break;
            case EffectVolume:
                // categories 0 and 3 (the remake's ambience and effects) both
                t.Audio.Effects = value;
                t.Audio.Ambience = value;
                Chosen(t.Audio, nameof(AudioSettings.Effects), nameof(AudioSettings.Ambience));
                break;
            case InterfaceVolume:
                // category 2 (the remake's interface and voice)
                t.Audio.Interface = value;
                t.Audio.Voice = value;
                Chosen(t.Audio, nameof(AudioSettings.Interface), nameof(AudioSettings.Voice));
                break;
            case ScrollSpeed: SetUser(t, CoreGameSettings.ScrollSpeedName, value); break;
            case BorderScrolling: SetUser(t, CoreGameSettings.BorderScrollingName, index == 1); break;
            case SmartCursor: SetUser(t, CoreGameSettings.SmartCursorName, index == 1); break;
            case FreeCamera: SetUser(t, CoreGameSettings.InvertLookName, index == 1); break;
            case InvertScrolling: SetUser(t, CoreGameSettings.InvertScrollingName, index == 1); break;
            case Autosave: SetUser(t, CoreGameSettings.AutosaveName, Math.Max(0, AutosaveSecondsOf(entryText))); break;
            case ConnectionType:
                t.Network.ConnectionType = index;
                t.Network.NotifyChanged();
                break;
        }
    }

    // a core.game user setting: changed (and kept in the profile by the game) when the value is valid and new
    static void SetUser(OptionTargets t, string name, object value)
    {
        if (t.User.Find(name) is not { } d || !d.Accepts(value) || Equals(t.User.Value(name), value)) return;
        t.User.Set(name, value);
    }

    /// <summary>
    /// <c>LoadOptionValue</c> S 005e55b0: what option <paramref name="option"/>'s control shows of its setting, for a combo box of
    /// <paramref name="count"/> entries whose texts as shown are <paramref name="shownTexts"/> (the autosave). The video mode is
    /// chosen by <see cref="VideoModeEntries"/>. Without a lobby the lobby's options are disabled and keep their selection.
    /// </summary>
    public static OptionShown Load(int option, OptionTargets t, int count = 0, IReadOnlyList<string>? shownTexts = null)
    {
        switch (option)
        {
            case DisplayMode: return OptionShown.Entry(t.Window.Mode == WindowMode.Windowed ? 1 : 0);
            case GroundDetail: return OptionShown.Entry(ComboIndex(t.Render.GroundDetail, count));
            case ShadowQuality: return OptionShown.Entry(ComboIndex(ShadowQualityOf(t.Render.Shadows, t.Render.ShadowMapSize), count));
            case ShadowDetail: return OptionShown.Entry(ComboIndex(t.Render.ShadowQuality / 6f, count));
            case MirrorStrength: return OptionShown.Entry(ComboIndex(t.Render.ReflectionDetail / 4f, count));
            case MirrorQuality: return OptionShown.Entry(ComboIndex(MirrorQualityFraction(t.Render.MirrorQuality), count));
            case ObjectDetails:
                return OptionShown.Entry(ComboIndex(t.Render.BuildingLod == BuildingLodMode.Part0 ? 1f : t.Render.ObjectDetails, count));
            case Detail: return OptionShown.Entry(ComboIndex(t.Render.Detail, count));
            case TextureQuality: return OptionShown.Entry(ComboIndex(t.Render.TextureQuality, count));
            case LobbyShadowQuality: return Lobby(t, ComboIndex(ShadowQualityOf(t.Render.Shadows, t.Render.ShadowMapSize), count));
            case LobbyMirrorQuality: return Lobby(t, LobbyGraphics.Mirror(t.Render) ? 1 : 0);
            case LobbyShaderDetail: return Lobby(t, LobbyGraphics.HighShaderDetail(t.Render) ? 1 : 0);
            case LobbyTextureQuality: return Lobby(t, ComboIndex(t.Render.TextureQuality, count));
            case LobbyObjectDetails:
                return Lobby(t, ComboIndex(t.Render.BuildingLod == BuildingLodMode.Part0 ? 1f : t.Render.ObjectDetails, count));
            case LobbyInvertMouse: return Lobby(t, t.User.Get<bool>(CoreGameSettings.LobbyInvertMouse) ? 1 : 0);
            case MasterVolume: return OptionShown.Slider(t.Audio.Master);
            case MusicVolume: return OptionShown.Slider(t.Audio.Music);
            case EffectVolume: return OptionShown.Slider(t.Audio.Effects);
            case InterfaceVolume: return OptionShown.Slider(t.Audio.Interface);
            case ScrollSpeed: return OptionShown.Slider(t.User.Get<float>(CoreGameSettings.ScrollSpeedName));
            case BorderScrolling: return OptionShown.Entry(t.User.Get<bool>(CoreGameSettings.BorderScrollingName) ? 1 : 0);
            case SmartCursor: return OptionShown.Entry(t.User.Get<bool>(CoreGameSettings.SmartCursorName) ? 1 : 0);
            case FreeCamera: return OptionShown.Entry(t.User.Get<bool>(CoreGameSettings.InvertLookName) ? 1 : 0);
            case InvertScrolling: return OptionShown.Entry(t.User.Get<bool>(CoreGameSettings.InvertScrollingName) ? 1 : 0);
            case Autosave:
                return shownTexts is not null && AutosaveEntry(t.User.Get<int>(CoreGameSettings.AutosaveName), shownTexts) is { } entry
                    ? OptionShown.Entry(entry) : OptionShown.Leave();
            case ConnectionType: return OptionShown.Entry(t.Network.ConnectionType);
            default: return OptionShown.Leave();
        }
    }

    // the lobby's options: with a lobby its value and enabled, without one disabled and left as the layout gives it; the original
    // reads the lobby's own values, the remake the game's settings they share (LobbyGraphics)
    static OptionShown Lobby(OptionTargets t, int value) => t.LobbyExists ? OptionShown.Entry(value, true) : OptionShown.Leave(false);
}
