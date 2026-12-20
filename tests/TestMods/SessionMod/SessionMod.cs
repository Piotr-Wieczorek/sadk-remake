using Sadk.Engine.Mods;
using Sadk.Engine.Simulation;
using Sadk.Session;
using Sadk.Session.Net;

namespace SessionMod;

/// <summary>
/// A vote a player casts in the room or the match (docs/remake/multiplayer.md §5 "Session messages"): a session message of the
/// mod's own, sent by a slot's holder.
/// </summary>
public sealed record Vote(int Choice, string Note = "");

/// <summary>
/// The host's word on the vote's outcome: only the host may send it.
/// </summary>
public sealed record Outcome(int Winner);

/// <summary>
/// A transport of the mod's that counts the commands submitted to the match (docs/remake/multiplayer.md §2 "Links").
/// </summary>
public sealed class Counting(ICommandTransport inner) : CommandTransportWrapper(inner)
{
    public int Count { get; private set; }

    public override SubmitResult Submit(int sender, IGameCommand command)
    {
        Count++;
        return base.Submit(sender, command);
    }
}

/// <summary>
/// A test mod that opens the network session (docs/remake/mod-api.md api-42): its own session messages, a link of its own (an
/// in-process one, standing in for another platform's) and a transport that wraps every match's, registered through the
/// context and gone with the mod.
/// </summary>
public sealed class SessionModEntry : IMod
{
    public void OnLoad(ModContext ctx)
    {
        ctx.Register(SessionMessages.Registry, "sessionmod.vote", SessionMessageType.Of<Vote>(EventSender.SlotOwner));
        ctx.Register(SessionMessages.Registry, "sessionmod.outcome", SessionMessageType.Of<Outcome>(EventSender.Host));
        var hub = new LoopbackHub();
        ctx.Register(NetLinks.Registry, "sessionmod.loop", new NetLinkKind(_ => hub.Host(), _ => hub.Join()));
        ctx.Register(CommandTransports.Registry, "sessionmod.count", new CommandTransportKind(r => new Counting(r.Transport)));
    }
}
