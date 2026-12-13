# Multiplayer between remakes (milestone 4) [draft]

The network of the remake's matches: how peers find and reach each other, how the lockstep travels, how maps and mods come
along, and how a match survives a desync, a lost player and a lost host. The decisions behind it (the maintainer, 2026-12-10):
no crossplay with the original; the host opens its own port first (UPnP), then the lobby helps punch through NAT, the relay
(gamebridge) comes last and only for lobby games; assetshare is part of the game, on LAN too; a lost host hands over to a
successor. Everything here is **[draft]** until the maintainer confirms it; facts about today's code are tagged.

## 1. What there is today [implemented]

| Part | Where | State |
|---|---|---|
| The session layer: the original's `NComm_Manager` (network-session.md §2–§4) | `Sadk.Session/Net/NetSession*.cs` | join with its gates (protocol, content hash with the lockstep build id, password), the room, the match start, the lockstep of §3.7 as the tick driver's `ICommandTransport` (commands run two net ticks after they were queued, in the host's merge order), the per-net-tick checksum and, where it differs, the per-system state hashes that name the systems |
| The transport under it | `INetLink` (`NetLink.cs`) | a star: the host in the middle relays; three ordered channels (immediate, client tick package, merged tick package); runs over `LoopbackHub` (tests), `TcpLink` (the remake's framing), `TinCatLink` (the original's `tincat3` TCP protocol) |
| LAN games | `LanGame.cs`, `Sadk.Net/Lan` | the original's LAN announcement record over UDP broadcast; Join with IP |
| The online lobby | `Sadk.Net/Lobby` | login, the game list, remake rooms, the referee's seed, over the community's lobby server (`sadk-resurrected/lobby`, Python) |
| Maps from the host | `Sadk.Net/S2Tftp`, `SessionDescription.FetchMapFromHost` | the original's S2TFTP file transfer is ported; the remake does not fetch maps with it yet |
| A map's mods in a room | `RoomNeeds`, `MapGate`, mods.md §9.2 | the room names the mods it plays with; a player who lacks one is told which; nothing is fetched |
| Successor election | `Sadk.Net/Transport/TinCatReconnector.cs` | the original's rule (first peer with state 2, else the first in connection order) at the transport; no session uses it |

What is missing: a host behind NAT cannot be joined (TCP, no UPnP, no hole punching), a player who lacks the map or a mod
cannot join, a desync ends the match, a lost player is gone, a lost host ends the match for everyone. No LAN match between
two machines has been played yet (known-bugs.md).

## 2. The transport: UDP under the same session

**A UDP link** (`UdpLink : INetLink`) replaces `TinCatLink` as the match transport. The session layer stays as it is: the link
keeps the star (the host relays), the three channels and their order, so the lockstep, the room and the join run unchanged,
and the loopback and headless tests keep working.

- **Library** [decision 1]: **LiteNetLib** (MIT, pure C#, NuGet): reliable-ordered, sequenced and unreliable channels over one
  UDP socket, fragmentation of large messages, connection keep-alive and loss detection, a NAT punch helper, and simulated loss
  and latency for tests. It lives in `Sadk.Session`, which has no Godot, so headless `host`/`join` and the net tests keep working.
  The alternatives: Godot's ENet (`ENetConnection`) ties the session to Godot and drops headless hosting; WebRTC data channels
  need the `webrtc-native` GDExtension on desktop and a signalling server, and bring ICE where a simpler ladder (§3) does.
- **Channels**: the three of today on reliable-ordered channels; a fourth for files (§4), reliable-ordered but its own, so a
  transfer never holds the lockstep back; pings and the per-tick checksums on an unreliable channel of their own.
- **Input redundancy** [round 2, after measuring]: every client package repeats the commands of its last few net ticks on the
  unreliable channel, so a lost datagram is covered by the next one instead of a resend round trip (the maintainer, 2026-12-10:
  it "enables real time resync"). Reliable-ordered stays the guarantee; redundancy only shortens a stall. Measured first with the
  library's simulated loss on the loopback.
- **LAN discovery** [decision 2]: the remake's own announcement over the same UDP socket (an unconnected broadcast with the
  room's record), in place of the original's TinCat records, since crossplay is gone. Join with IP stays.
- **TinCatLink** [decision 2]: removed once the UDP link carries LAN and lobby games; the lobby's own protocol
  (`TinCatLobbyClient`) stays, since the community's lobby server speaks it.

## 3. Reaching the host: the connection ladder

A host tries to be reachable, and a joiner tries each way in turn; the first that connects wins. The order (the maintainer,
2026-12-10):

1. **Direct.** The host maps its game port on the router (**UPnP**) when it opens a lobby game or a LAN game marked public (the
   options' Multiplayer tab, "Open LAN game to public"), and removes the mapping when hosting ends. Behind an interface
   (`IPortMapper`) in `Sadk.Session`: the game gives it Godot's `UPNP` (Godot first), headless gives none. A manually forwarded port
   counts as direct too. A local-network LAN game opens nothing.
2. **Hole punching** (lobby games only: it needs a rendezvous). Each side asks the lobby server's UDP echo for its outside address
   (STUN-style), the lobby passes each side's addresses (outside and LAN) to the other through the room, and both send to each
   other at once from the game socket until one datagram gets through; then the link connects over that path. Works through the
   common NATs (full cone, restricted, port-restricted); fails between two symmetric NATs.
3. **Relay** (lobby games only): the lobby server forwards the datagrams between the two sides (a UDP relay keyed by the room and
   a session token the lobby gives both sides). The remake's own successor of the original's `gamebridge`, which relayed TinCat's
   TCP: it relays the UDP link instead. Rate-limited, only for logged-in players of one room.

A public LAN game joined by IP has no rendezvous: only direct works there. The room shows which way each player came in, and a
joiner who reaches the host by no way is told so, with the host's port to forward.

**The lobby server** (`sadk-resurrected/lobby`, Python) gets three parts [decision 5]: the UDP echo, the address exchange for a
room's players, the relay. Bandwidth: a match's lockstep is a few kilobytes a second per player; a relayed transfer (§4) is more,
so the relay may refuse files above a size and leave them to a direct path.

## 4. Assetshare: maps and mods come along

A player who lacks the room's map or a mod of its match set gets it from the host, on LAN and in the lobby (mods.md §9.2):

1. On join, the host's description names the map (package and content hash) and the match set (id, version, content hash per
   mod, mods.md §9.1); the joiner compares with what it has (`RoomNeeds` already lists the differences).
2. What it lacks it requests on the file channel: the map package as it is, a mod as the zip `ModPack.Pack` makes (the map
   editor's carried mods use the same bytes). Chunked, compressed, resumable (chunks by offset), checked against the content
   hash when complete.
3. Received maps go to the user folder's `maps-received/`, mods to `mods-received/` (mods.md §4); a later match finds them there
   and fetches nothing.
4. A mod whose manifest says `Transfer="forbidden"` is not sent: the join fails with the mod's name. A mod with code, and a map
   with a C# script, asks the player first (`MapGate`'s question, map-editor.md §6.3): who declines does not join.
5. When the joiner's running mod set differs from the match set it switches in the process (mods.md §9.3) and joins again by
   itself; registry checksum and match-set hash are compared once more.

## 5. Keeping a match alive

All three rest on one move: **the host sends its world as save bytes** (`SimHost.Save`) at a net tick boundary over the file
channel, the peer loads it (`World.Load`) and goes on from that net tick with the commands that follow.

- **Resync after a desync** [decision 4]: today a differing checksum ends the match with the report of the systems that differ.
  Then: the host resyncs the peer that differs (the host's state wins), the match pauses for everyone while it loads, and the report
  goes to the log for the bug. After the third resync in one match the match ends as today, since something keeps diverging.
- **Reconnect** [decision 3]: a player whose link drops keeps the slot (found again by the player's lasting `NetGuid`,
  network-session.md §2.2). The match pauses for everyone up to a limit (60 s proposed) with a message; the player's game
  reconnects by itself through the ladder, gets a resync, and the match goes on. After the limit the slot goes on without its
  player (no commands; the original's leave rule).
- **Host migration**: when the host's link drops, every peer holds the whole state and the command log. The successor is
  chosen the same way on every peer (the first remaining player in slot order; the original's `TinCatReconnector` rule is the
  model); it becomes host on its own socket, the others reach it through the ladder (direct, hole punch, relay; in a star the clients
  learn each other's addresses from the host's room data beforehand), and the match resumes from the last net tick every peer
  confirmed. A peer that ran a later net tick than others (it got the old host's last package) is resynced from the new host. A LAN
  game without a reachable successor ends as today.

## 6. What stays as it is

The lockstep rules (the original's, network-session.md §3.7), the join gates, the room, the match setup and identity, saves and
replays (a network match's command log is the same as today's), the lobby's login and game list, the chat. A desync is still found
the same way (per-net-tick checksum, then the per-system state hashes).

## 7. Tests

- The session over `LoopbackHub` as today; the UDP link on 127.0.0.1 with the library's simulated loss and latency: a match of
  thousands of ticks with 5–20 % loss ends with the same checksums as without.
- Headless `host` and `join` over the UDP link; assetshare between two headless processes with an empty user folder on one side.
- Resync, reconnect and migration as headless runs that cut a link or force a desync at a tick (`--desync-at` exists).
- NAT: a harness with Linux network namespaces (two NATs and a "public" side with the lobby server) where root is available;
  otherwise a live test between two homes. The rig and this machine share one LAN: they test direct and LAN, not NAT.

## 8. Decisions for the maintainer

1. **Library**: LiteNetLib (recommended), Godot's ENet, or WebRTC.
2. **LAN discovery and TinCatLink**: the remake's own LAN announcement and TinCatLink removed once UDP carries everything
   (recommended), or both kept.
3. **A lost player**: the match pauses up to 60 s, then goes on without the slot (recommended), or goes on at once.
4. **A desync**: the host resyncs the peer, at most three times a match (recommended), or the match ends as today.
5. **The lobby server**: the UDP echo, the address exchange and the relay go into the community's lobby server (it is the
   maintainer's repository; the relay costs its bandwidth).
