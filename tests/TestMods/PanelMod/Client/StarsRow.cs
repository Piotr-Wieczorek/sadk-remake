using Core.Game.Rendering.Selection;
using Godot;
using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;

namespace PanelMod.Client;

/// <summary>
/// The client part: the kind of the treasury's own row (<see cref="ComponentStars"/>) in core.game's row kinds.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public const string Stars = "panelmod.stars";

    public void OnLoad(ModContext ctx) => Register(ctx.Registrar);

    /// <summary>
    /// The row kind of the treasury's stars.
    /// </summary>
    public static void Register(Registrar to) => to.Register(ComponentRows.Registry, Stars, new StarsRow());
}

/// <summary>
/// The stars of a <see cref="ComponentStars"/> row: filled ones, then empty ones, in the slot's text font.
/// </summary>
public sealed class StarsRow() : ComponentRowKind(typeof(ComponentStars))
{
    public override Action<ComponentRow> Build(ComponentRowPlace place, ComponentRow row)
    {
        var text = place.Label("text", 0, place.Rect.Size.X, HorizontalAlignment.Left);
        return r =>
        {
            var s = (ComponentStars)r;
            text.Text = new string('*', s.Count) + new string('-', Math.Max(0, s.Of - s.Count));
        };
    }
}
