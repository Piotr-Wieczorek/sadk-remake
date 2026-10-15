using Godot;

namespace Sadk.Presentation.Rendering;

/// <summary>
/// The world renderers' switches that apply at once (reflections, fog, sky, shadows, per-pixel light, blended foliage), as
/// a grid of labelled controls for any view that draws a world (core.game's map view, later the lobby). Its texts are
/// keys of the engine's text tables (<c>game/language/&lt;lang&gt;/engine.txt</c> in the engine layer): a label
/// <c>!engine.render.&lt;name&gt;</c>, an option <c>!engine.render.&lt;enum type&gt;.&lt;value&gt;</c>; controls translate them.
/// </summary>
public sealed partial class RenderSettingsPanel : GridContainer
{
    readonly RenderSettings settings = null!;

    /// <summary>
    /// For Redot, which makes a node type's objects itself in some cases.
    /// </summary>
    public RenderSettingsPanel() { }

    public RenderSettingsPanel(RenderSettings settings)
    {
        this.settings = settings;
        Name = "RenderSettings";
        Columns = 2;
        Choice("!engine.render.reflections", settings.Reflections, v => settings.Reflections = v);
        Choice("!engine.render.fog", settings.Fog, v => settings.Fog = v);
        Choice("!engine.render.sky", settings.Sky, v => settings.Sky = v);
        Toggle("!engine.render.shadows", settings.Shadows, v => settings.Shadows = v);
        Toggle("!engine.render.pixellight", settings.PixelLight, v => settings.PixelLight = v);
        Toggle("!engine.render.foliage", settings.BlendedFoliage, v => settings.BlendedFoliage = v);
    }

    void Choice<T>(string label, T current, Action<T> set) where T : struct, Enum
    {
        AddChild(new Label { Text = label });
        var o = new OptionButton();
        var values = Enum.GetValues<T>();
        foreach (var v in values) o.AddItem($"!engine.render.{typeof(T).Name}.{v}");
        o.Selected = Array.IndexOf(values, current);
        o.ItemSelected += i =>
        {
            set(values[i]);
            settings.NotifyChanged();
        };
        AddChild(o);
    }

    void Toggle(string label, bool current, Action<bool> set)
    {
        AddChild(new Label { Text = label });
        var c = new CheckBox { ButtonPressed = current };
        c.Toggled += v =>
        {
            set(v);
            settings.NotifyChanged();
        };
        AddChild(c);
    }
}
