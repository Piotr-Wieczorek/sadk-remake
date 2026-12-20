using Sadk.Engine.Mods;

namespace NavalCombatFix.Client;

/// <summary>
/// navalcombatfix's client half: the sea route's invasion action (<see cref="InvasionButton"/>), on core.game's opened surface
/// (the selection actions). It never changes simulation state; it reads the simulation half's views and sends its commands.
/// </summary>
public sealed class ClientEntry : IClientMod
{
    public void OnLoad(ModContext ctx) => InvasionButton.Register(ctx.Registrar);

    public void OnUnload(ModContext ctx) { }
}
