# Multiplayer between remakes (milestone 4)

The network of the remake's matches: how peers find and reach each other, how the lockstep travels, how maps and mods come
along, and how a match survives a desync, a lost player and a lost host. The decisions behind it (the maintainer, 2026-12-10):
no crossplay with the original; the host opens its own port first (UPnP), then the lobby helps punch through NAT, the relay
comes last and only for lobby games; assetshare is part of the game, on LAN too; a lost host hands over to a successor. The five
open questions of the draft (§8) were settled with the draft's recommended options when the milestone was built (2026-12-13);
the maintainer confirms or changes them.

## 1. The parts

| Part | Where | What it does |
|---|---|---|
| The session layer: the original's `NComm_Manager` (network-session.md §2–§4) | `Sadk.Session/Net/NetSession*.cs` | the join with its gates (protocol, content hash with the lockstep build id, password), the room, the match start, the lockstep of §3.7 as the tick driver's `ICommandTransport`, the per-net-tick check (§6) and the per-system state hashes that name the systems that differ; resync, reconnect and the host change (§5) |
| The transport | `INetLink` (`NetLink.cs`) | a star (the host relays); the session's channels in the order they were sent; `UdpLink` for matches, `TcpLink` and `LoopbackHub` for tests |
| The UDP link | `UdpNode.cs`, `UdpLink.cs` | LiteNetLib on one socket per game (§2) |
| LAN games | `LanGame.cs` | the remake's own announcement and list (§2); Join with IP |
| The connection ladder | `Rendezvous.cs` (`Rendezvous`, `LadderLink`), `PortMapper.cs`, the client's `GodotPortMapper` | UPnP, hole punching and the relay through the lobby's rendezvous (§3) |
| Assetshare | `AssetShare.cs`, `RoomAssets.cs`, `Sadk.Engine/Assets/ReceivedAssets.cs` | maps and mods from the host (§4) |
| The online lobby | `Sadk.Net/Lobby` | login, the game list, the referee's seed, over the community's lobby server (`sadk-resurrected/lobby`, Python), whose rendezvous and relay are described in its `docs/rendezvous-protocol.md` |

## 2. The transport: UDP under the same session

**The UDP link** (`UdpLink : INetLink`) carries every match. The session layer is the same over any link: the link keeps the
star (the host relays), the session's channels and their order, so the lockstep, the room and the join run unchanged over the
loopback of the tests, TCP (headless `--transport=tcp`) and UDP.

**One wire form** [implemented, protocol 6] (`NetCodec`, mod-api.md decision 7). Every game command travels in the
remake's form: the event header with the class `0x5adc0101` and the command's wire id (the original's id for a base command,
a hash of the id with the top bit set for a mod's), the sender's net id and slot, then the command in its registry form
(`CommandRegistry.Write`: the wire id as a varint and the fields as a block) as a block. The original's per-class event
layouts (game-commands.md §2.2: `Event1Integer` with a float's bits, `EventData`, `EventInt64_1Integer`) are gone with
crossplay; a command in such a class is refused, and a peer of protocol 5, which wrote them, is refused at the join's first
gate. A mod's command, a session event and a command log keep their bytes (`WireFormTests`). The session's own events keep
the original's classes and layouts where they have them (a format, not a mod's vocabulary).

**Who pumps the session** [implemented]. In a match the tick driver does, as the lockstep's transport: with the ticks on
their own thread (sim-boundary.md §4.3) that is the simulation thread, every turn of its loop and at least every 2 ms
while the gate holds a tick or none is due, so a package is taken and answered without waiting for a frame; the gate,
the net tick, the exchange of the checks and the boundary's commands run on that thread as they ran in the frame. The match's
frame on the main thread reads the session's state under the session's lock (the notices, the description, the waiting
and hang texts, what a resync asks) and the driver's net tick from its last clock stamp. The session's events for the
interface (`DescriptionChanged`, `ChatReceived`) are raised on the main thread alone: the match names it
(`NetSession.EventThread`) before the simulation thread starts and raises what arrived once a frame
(`NetSession.RaiseEvents`). In the room, before a match, the main thread pumps the session itself.

- **Library** [decision 1]: **LiteNetLib** 2.1 (MIT, pure C#), in `Sadk.Session`, which has no Godot, so headless `host`/`join`
  and the net tests run it. One socket per game (`UdpNode`, IPv4); the library's reliable-ordered delivery, fragmentation of large
  messages, keep-alive and loss detection (8 s without a datagram ends a connection).
- **Lanes**: the immediate, client-package and merged-package channels share one reliable-ordered lane, so their order among each
  other is the order they were sent in, as over TCP; the file channel (§4, and a resync's world, §5) has a reliable-ordered lane of
  its own, so a transfer never holds the lockstep back. A third, unreliable lane exists for input redundancy (below).
- **The greeting**: a client's connection request carries the way it came (LAN, direct, punched, relayed), whether it comes back
  to a slot, and its own network addresses; the host answers with the client's id and the address it sees the client at. A
  host takes no new players once the match loads (`CloseSession`), only players who come back.
- **The node's packet layer** (`NodeLayer`): the lobby's rendezvous speaks plain datagrams beginning `SADKU1 ` on the link's own
  socket (§3); they pass under the library both ways. The layer also drops a share of what arrives for tests and measurements
  (`--loss`, the library's own simulation exists only in its debug build), and cuts the socket for a while (`--cut-at`).
- **Input redundancy** [TODO]: repeating a client package's last commands on the unreliable lane, so a lost datagram is covered
  by the next one instead of a resend. Not built: with 15 % loss a match stays in sync and only slows (`UdpLockstepTests`); it is
  added when measured stalls call for it.
- **LAN games** [decision 2]: the host sends its room's record (`LanRoomInfo`: name, map and GUID, humans, game port, protocol,
  password, what the room needs) from its game socket to `network.ini`'s `broadcastPort`, to the limited broadcast and to each
  network's directed broadcast, once a second and when the room changes, until the match loads; the list (`LanBrowser`) takes
  the sender's address as the host's. The original's TinCat records and `TinCatLink` are gone: the remake plays only with remakes.
  A LAN game needs the host's UDP game port and UDP `broadcastPort` (6582) open in a firewall.

**Links** [implemented; the lobby's rooms stay UDP's]. A link is a named way to carry a session (`NetLinks`, registry
`engine.netLinks`; `NetLinkKind`: how a host listens and how a joiner connects, each returning an `INetLink`). The engine has
`engine.udp` (`UdpLink`) and `engine.tcp` (`TcpLink`, no reconnect); a mod's entry under a built-in name takes its place. The
LAN's rooms open `engine.udp` by name, so a mod that registers or wraps it carries them whole: the room's announcement (from
the UDP link's socket, or for another link from a socket of the announcement's own with the port that link names,
`LanAnnouncement`), the join, and the fetch of a map or mod a player lacks (§4: `RoomFetch` on a connection of the same name,
`AssetShareTests.ARoomOnAModsLinkIsAnnouncedAndItsMapAndModComeOverThatLink`). The headless runner opens any name
(`--transport=<name>`, `--lan` with it; `udp` and `tcp` keep the runner's own sockets with their loss options), and its fetch goes
on the same link. A link that is an `IRejoinLink` gives its matches the reconnect and the host change (with `IHostLink`, the new
host's tries of §5), its ways back bound to the match (`Match`, §5 "The way back"); one that is an `IListeningLink` names its
port (the LAN record carries it, a public room maps it at the router). **The lobby's rooms run on the engine's UDP link**: the
connection ladder (§3) speaks to the rendezvous, punches and binds the relay from the UDP link's own socket and connects from it
rung by rung, which no other link offers. A lobby room on a game with a mod's link under `engine.udp` still opens the UDP link,
and the game says so in its log (`LobbyOverlay`); headless `--rendezvous` with `--transport=<name>` is refused with the reason. A
mod's link in the lobby needs a contract of its own: a datagram outside the link's connections from its socket, the datagrams that
arrive outside them, and a connection to the next rung from the same socket (docs/known-bugs.md, "The lobby's rooms on a mod's
link"). The match's transport (offline, a replay's,
the network session) passes through every entry of `CommandTransports.Registry` (`engine.commandTransports`) in order before
the tick driver takes it (`CommandTransports.Apply`, the game's match and the headless runner): a mod's
`CommandTransportWrapper` records, filters or delays commands, or a transport of its own replaces the one chosen.

**The slot's nation** [implemented]. A room's slot keeps its nation's id (`SessionSlot.Tribe`: the id of a tribe entry, the
original's or a mod tribe's hash; -1 none), where the original keeps an index 0..2 into its table of three and looks the
nation up by name (`NComm_GetNationIdForTribe` S 004538b0). The room's setup takes the slot's nation as it is
(`BuildRoomSetup`), so a mod's tribe plays in a LAN or lobby room; the room dialog offers the original's three by their names,
then the registry's other named tribes as the free game does (`RoomTribes.Entries`), and a player starts the room with room
tribe 0's nation (`LobbySetupGameDialog.DefaultNation`). A room's save records its players' nations (`RoomSavePlayer.Tribe`).

**The slot count** [implemented]. A description has the original's six slots unless its setup or its room needs more, up to a
setup's eight (`SessionDescription.MaxSlots`): a setup-hosted session takes the setup's slots up to its last player, a room grows
with its map's player count (`HostRoom`, `SetGameSettings`) and a room's save with its humans (`SetRoomSave`); the count travels
at the head of the description's slots. The room dialog has eight rows (`RoomRows`): the original's six and the remake's
`PlayerSeven` and `PlayerEight` (core.game's `patches/lobby-rows.xml`: a fourth column, the dialog 68 pixels wider, rows 1 to 4
on the upper line and 5 to 8 on the lower). A room on a map opens a seat per start position, two at least
(`RoomRows.Seats`); a row the description has no slot for, or past the room's player count, shows `!LOBBY_SLOT_DISABLED` as the
original's rows past a smaller map's players and sends nothing (`RoomRows.Shows`; `RoomSeatTests`: rooms of 2, 6, 7 and 8 seats
on the LAN's and the lobby's options over UDP, a room from a save of seven or eight humans). The team button reaches a team per
seat (`OnCycleTeam` S 00453290), so eight players can each have their own; a team without an emblem (the original's table
S 0087a7c8 has six; core.game's `visuals/team-emblems.xml` and a mod's patch add more, `TeamEmblems`) shows its number in the
button's text, as the free game's does. The host refuses a team past its seats or a start position the room lacks, a
player's or its own (`NetSession.SeatValid`; the original takes any, and a start position past the map's players put the
player on a seat the map lacks). A computer seat's difficulty is the host's (the row's `PlayerDifficulty`: a level, or an
offered AI profile with its level, `AiDifficulties`; docs/remake/mods.md §6.2): its level (`SetSlotAiLevel`) and the slot value
`core.game.aiProfile` (`SetSlotValues`) on the wire as before; the host refuses a level or a profile the set-ups do not offer
(`NetSessionOptions.AcceptAiLevel`, `AcceptComputerValue`).

**The slot's values** [implemented on the wire; the settings' side TODO]. Beside the original's fields (tribe, colour, team,
start position, computer level) a room's slot carries values by name (`SessionSlot.Values`, ordered by name, at most 64): the
per-slot match settings of mod-surface.md P18 (a handicap, a computer player's profile, a start choice). The host sets any
slot's (`NetSession.SetSlotValues`), a player sends its own (`SendSlotValues`, the remake's event 0x3f008, from the slot's
holder: the host sets them on the sender's slot from the link and keeps what `NetSessionOptions.AcceptSlotValue` accepts); a
human slot whose values change is no longer ready. They travel at the end of the description's remake part, written only when
a slot has one. [TODO] The room's setup (`BuildRoomSetup`) and a setup-hosted session (`Host`) carry them to and from
`MatchSlot` once it has per-slot values (M10's slot scope, mod-api.md).

## 3. Reaching the host: the connection ladder

A host tries to be reachable, and a joiner tries each way in turn; the first that connects wins.

1. **Direct.** A host of a lobby game, or of a LAN game open to the public (the options' Multiplayer tab), has the router forward
   its UDP game port (UPnP: `IPortMapper`, the game's `GodotPortMapper` on Godot's `Upnp`, on a worker; a lease of two hours) for
   as long as its session lives (`NetSession.OnShutdown`). A port forwarded by hand counts as direct too. A LAN game that is not
   public opens nothing and takes only peers of its own networks. Headless maps no port.
2. **Hole punching** (lobby games: it needs the lobby's rendezvous, UDP port 7074 on the lobby server). The host registers its
   socket for its lobby game every five seconds (`HOST`); a joiner asks for its own outside address (`ECHO`) and meets the host
   (`MEET`); the rendezvous tells both sides each other's outside and own addresses (`PEER`), and both send to each other from the
   game socket at once (`PUNCH`) while the joiner connects: to the host's own addresses when both sit behind one NAT, else to its
   outside address. Works through the common NATs; fails between two symmetric NATs.
3. **Relay** (lobby games): the rendezvous opens a relay socket per pair with a token; both sides bind it (`BIND`) and the
   joiner connects to the relay's address. Rate-limited per pair, closed when idle, only for logged-in players of the game.

`LadderLink` is a joiner's link that climbs: what fails on a rung stays inside, and the session hears once that the host was
reached by no way, with each rung's reason. The meeting at the rendezvous starts beside the direct try, so the punch is ready when
the direct try gives up (four seconds a rung). The host knows which way each player came in (`UdpPeerInfo.Path`: own network,
direct, punched through, relayed) and logs it; the other players learn it from the host's peer list (`PeerAddressesEvent`, sent
again at every join; `NetSession.WayInOf`). The room screen shows it over each human player's ready state
(`LobbySetupGameDialog`'s `PlayerWayIn`, core.game's `patches/lobby-wayin.xml`, the remake's texts `!core.game.net.way.*`), and the match's network info (key `x`,
`menunetinfo.xml`, `nMenu::NetInfo` S 005fd080, refreshed every second by `RefreshInfo` S 005fd5a0) shows it where the original
shows the slot's line type (`!MODEM` .. `!LAN`, a line type the remake does not have): `!Host` or `!Client`, the way in (the
host's own line `!NONE`) and `(+)`/`(-)` for a filled slot.

**The lobby server** [decision 5] has the echo, the address exchange and the relay (`sadk-resurrected/lobby`,
`sadk_lobby/rendezvous.py`, its `docs/rendezvous-protocol.md`); the relay can be turned off (`SADK_RELAY`).

## 4. Assetshare: maps and mods come along

A player who lacks the room's map or a mod of its match set gets it from the host, on LAN and in the lobby (mods.md §9.2):

1. A player refused at the join (`!MAP NOT EXISTING`, or `!CHECKSUM MISMATCH` with what the room needs) works out what it lacks
   (`RoomFetch.Wanted`): the map when no package of its GUID has the room's hash, else the host's mods it does not have.
2. It asks the host on the file channel (`AssetFetcher`, `AssetServer`): the map package as it is, a mod as the zip `ModPack.Pack`
   makes. Packed with Brotli, in chunks by offset with acknowledgements and a window, resumable from a part file whose hash names
   the packing, checked by SHA-256 when complete. The host sends only the room's map and the room's mods (`RoomAssets`).
3. Received maps go to `<user folder>/maps-received/<name>-<hash>.sadkmap`, mounted as `maps/received/`; received mods to
   `<game folder>/mods/received/<id>-<version>-<hash>/` (mods.md §4). The room's set is the host's: a received copy is the one
   loaded for the match, and the player's own simulation mods the host does not play with are left out.
4. A mod whose manifest says `Transfer="forbidden"` is not sent: the player is told the mod's name. A mod with code, and a map with
   a C# script, asks the player first (`MapGate`'s question, map-editor.md §6.3); who declines does not join.
5. Then the player joins again by itself (up to three rounds), and the gates compare once more.

## 5. Keeping a match alive

One move carries the remake's additions: **the host sends its world as a save** at a tick where it holds, with its tick counters,
its check of the net tick and the merged packages still to run there, on the file channel (packed with Brotli; about 0.4 MB
for a two-player map at the start). The player loads it (`World.Load` with its own seats, `SaveGame.Seats`, so its view and the
per-machine values are its own) and drives it on from the host's tick at the host's game speed (`SimHost.Resume` sets the speed
from the host's ticks per net tick: a load starts at speed 1, the original's, which would part a player resynced from a host
at speed 2 again at once; `RejoinTests.APlayerResyncedAfterAnUpgradeGoesOnInSync`); it sends its packages from the first one
the host lacks, and for one the host lacks below the host's net tick the host puts in one with its own check (at the match's
first net tick, which has no check of the host's yet, an empty one), so no package arrives twice and none is missing. The drivers (the game's match view, headless) hand the save when
`NetSession.ResyncSaveWanted` asks and load one when `NetSession.ResyncWanted` brings it; the game builds the match view again from
it, the session carried on. The game's host takes that save as a request to its simulation thread (`SimHost.RequestSave` without a
file, sim-boundary.md §9), once the driver stands at the net tick asked for, and hands the session the capture when it is told; a
capture of another net tick is not handed over, and the save is asked for again.

- **Resync after a desync** [decision 4]: the host finds the players whose check differs from its own at the compared net tick,
  holds, asks them to stop (`ResyncHold`; their answer comes after every package they sent), and sends its world; the host's world
  wins, the match waits for everyone while they load, the report of the systems that differed goes to the log. The original's
  letters stay: `!DESYNC DETECTED` (naming what differed, §6), then `!RESYNC DETECTED` when the checks agree again. After three resyncs in one match
  (`NetSessionOptions.Resyncs`) the match goes on as the original's does, with the letter and without a resync. A resynced
  player's view is built again from the host's world, which holds only the host's message list (a save keeps the saving machine's):
  the player keeps its own list, letters included (`ActiveNetworkMatch.Messages`, the loaded world's record of it set aside). A
  player the host holds before its own check of that net tick gets the resync's letters only (`ResyncHold` carries the round, not
  the part); the host, and a player whose check came first, get the desync's letter with the part. Seen in the game on 127.0.0.1:
  the letter naming the part (`!DESYNC DETECTED (core.game.settlers)`) on the game as the host, one resync, the match in sync at
  speed 2 afterwards, with the game as the host and as the resynced player.
- **Reconnect** [decision 3]: a player whose connection ends in a running match keeps its slot (found again by its `NetGuid`) for
  60 s (`ReconnectSeconds`); the match waits for everyone with a letter. The player's game runs the packages it has, then comes
  back by itself on its own socket (a greeting that comes back to a slot, `RejoinEvent` 0x3000e), gets the host's world, and the
  match goes on. The host's packages know a block by the net id of the connection it came on, and the player comes back on a new
  one: the blocks it sent before are bound to its new net id (`NetSession.RebindBlocks`, `TickPackageList.Rebind`), so a package
  the host holds counts as sent; the player sends from the first one at or after the host's net tick that the host's packages
  lack, and the host puts in one with its own check for each it lacks below its net tick (`NetSession.SendResync`; an empty one at
  the match's first net tick, whose check the host does not keep: else the host waited for it and the player never sent it,
  `RejoinTests.PlayersBackBeforeTheFirstNetTickClosedAreNotWaitedForThere`). The host
  often holds the player's packages up to its own net tick, when its own machine stopped for longer than the disconnect timeout
  or it held the match for another player
  (`RejoinTests.APlayerDroppedWhileTheHostHoldsItsNewestPackagesComesBackAndTheMatchGoesOn`). A hold for the host's world ends with
  the connection it came on: a player that loses the host whose world it waits for comes back again without waiting for that
  world (one that had come is still loaded, and its tick is the frozen point), and the host it reaches, or the player itself as
  the next host, holds anew (`RejoinTests.APlayerHeldForTheWorldOfAHostThatIsGoneHostsNextAndTheMatchGoesOn`). A player who does
  not come back in time leaves as by the original's leave rule (0x3000b, 0x2002B). A save the host loads into the match (§9) goes
  on when every player of its round dropped: the host loads it alone, and a player who comes back gets the loaded world.
- **Host change** (network-session.md §3.9, the original's reconnect machine, ported, with the remake's order, walk and way back):
  a player whose host connection ended runs out the packages that came (state 1), then tries the old host (the remake's: two
  tries; a host that is still there keeps the slot as above), then walks the order below. The next host becomes the host on its
  own socket (`IRejoinLink.BecomeHost`), so the address the others know stays valid; the others learn every player's addresses
  from the host's peer list (`PeerAddressesEvent`) and come back to it with `timeClientWaits`, `timesClientRetries` and
  `timeClientWaitsFailed` (`network.ini [Reconnector]`). The new host waits `timeHostWaitForClients` (30 s) or until everyone is
  back and sends 0x3000f. A player that froze where the new host did goes on as in the original; one that froze elsewhere gets the
  new host's world (the original kicks it with `!COULD NOT RECONNECT`) and waits for it: the new host holds it (`ResyncHold`)
  before its 0x3000f, whose world comes later, once the new host's driver has captured it, so the player does not run on from its
  own frozen world in between (`RejoinTests.APlayerBackWithANewHostThatResyncsItWaitsForTheWorldAndTheMatchGoesOn`). The remake
  keeps the net tick length and the driver's sub-tick across the change (the original resets them to 4 and 0): every peer froze
  at the same point, so they agree without it.

  **The invariant: a match has one host.** Two machines that can reach each other never both go on hosting it; a machine goes on
  hosting without a player only when the two could not reach each other for the whole change (a partition), and then each side
  is told. The original breaks it: its next host is the first player of the host's peer list, and a player that does not reach
  that one hosts alone (`Reconnector_DropRemotePlayers` S 004109b0), so every player that missed the next host for a moment, and
  every player the others passed over, became a host of its own. The remake keeps it by three rules:

  1. **One order, alike on every machine** (`NetSession.Succession`): the human slots in slot order, the players the peer list
     shows as come through the relay after the others (they cannot be reached directly). It is taken once per match, when it
     starts running, from what every machine holds alike: the slots, which never move, and the peer list, which the host sends to
     everyone on the session lane on every join in the room, so that each list arrives before the start does. A player's
     own place is the one the others give it (its own entry in the list, not what it thinks of itself), and nothing in it depends
     on a player's state at the moment: a dropped player keeps its place, as does one just back. Out of it are only the players
     gone for good (`leftPlayers`: left by 0x3000b, kicked, or removed after their 60 s, the host's word to everyone).
  2. **The walk**: after the old host's tries, a machine tries the players before it in the order, one after the other, with
     `timesClientRetries` tries each; one that answers as a host is joined; one that does not is passed over; the machine whose
     own place comes hosts. Every machine passes over the same players in the same time, so the first player that is there hosts
     and the others reach it.
  3. **The way back** (`NetSession.PumpProbes`, `IHostLink.Probe`): a machine that hosts by the walk keeps trying, for 60 s
     (`ReconnectSeconds`) from then and every `timeClientWaitsFailed` seconds, the old host and every player before it in the
     order, from its own socket and without letting its players go (a connection that comes back to a slot of this match, closed
     once it is answered). When a host of this match answers, this host gives way: it tells its players to follow (`HostMoves`
     0x3f009, the slot of the host to follow), closes, comes back to that host as a player and gets its world (the resync above);
     its players do the same without trying it first. The UDP link lets each player go only once the player acknowledged every
     session frame sent to it (LiteNetLib's delivery event; a frame lost on the way is sent again meanwhile), or after the
     library's timeout: a player whose copy of `HostMoves` was lost still learns whom to follow (`UdpLinkGiveWayTests`). The test is the same on both sides, so between two hosts that reach each
     other exactly one gives way: the old host never does (it never learned of a change), and of two others the later in the order
     does.

  **The match's identity** (`SessionDescription.MatchId`, protocol `0x5adc0008`). The host that opens the session draws it (16
  random bytes, `NetSession.Host`, `HostRoom`), the description's remake part carries it to every player, and every machine keeps
  it for the session's life: a host change (the new host's description is the match's), a resync and a save loaded into the
  running match keep it; a room opened anew, one that starts from a save included, draws its own. Every way back names it: a
  player's return (`IRejoinLink.Rejoin`) and a new host's try (`IHostLink.Probe`), each link bound to it by the session
  (`IRejoinLink.Match`, `IHostLink.Match`). On the UDP link the connection request carries it and the host's greeting names its
  own: a host takes back only a return or a try that names its match and refuses the others at the request, and a player or a
  trying host takes only a greeting that names its match (none, from a host of protocol 7, is another). So a machine at an
  address where a host of this match was, which hosts another match now (the old host's player left and opened a room on the same
  port within the 60 s), answers no try of this match and takes none of its players back: the new host goes on, its players pass
  that address over in the walk as a host that is gone (`RejoinTests.AnotherMatchOnTheOldHostsPortDoesNotAnswerTheNewHostsTries`,
  `AnotherMatchOnTheOldHostsPortDoesNotTakeItsPlayersBack`; before the identity, any host of the protocol answered: the new host
  gave way to the other room, and it and its players were refused there with `!COULD NOT RECONNECT` and left their match). An
  answer that comes after the host stopped trying (its 60 s, or it gave way) finds no try and is dropped (`UdpLinkMatchTests`).
  The referee's seed could not serve: a LAN match has none (0), and the lobby draws a new one for a match continued from a save.

  A player that is missing when the new host's wait ends stays dropped (the remake's: the original removes it with 0x2002B), with
  its 60 s counted from the change: the match waits for it as for any dropped player, so a machine that gave way, its players and
  a player that was slow in its tries come back and get the new host's world instead of being removed after 30 s
  (`APlayerBackAfterTheNewHostsWaitGetsItsWorldAndTheMatchGoesOn`). With the world comes the host's view of the lockstep, the
  checks it expects and the players gone for good, which replaces the player's own: a machine that gave way counted itself alone
  and had removed the old host, and a player that comes back after the new host's wait never gets its 0x3000f and still counted
  the old host. One that is not back in 60 s leaves as above: every machine stops expecting its checks (a client finds the
  leaver's slot though it is dropped, `APlayerNotBackInItsTimeLeavesEveryMachinesCount`), and a machine that comes back after that
  is refused (`!COULD NOT RECONNECT`) and its session ends, so it does not go on hosting a match of its own.

  Why every view comes to one host (the tests are `RejoinTests`):
  - **A dropped player that is alive**: it does not know it is dropped, and nobody passes it over for it; it hosts if its place
    comes first and the others come to it, or it walks to the one before it like everyone else
    (`AHostGoneWhileAPlayerIsDroppedLeavesOneHost`).
  - **The others**: they hold the same order and walk it in the same time.
  - **A host gone during the player's 60 s**: the same, the dropped player's place stays where it was.
  - **A host gone just after the player's return, before the others heard of it**: a return changes no place, so nothing differs.
  - **A host gone during a resync or a load**: the hold for the host's world ends with the connection (above); a load goes with
    the host whose save it was, and the match goes on from the new host's world. A player whose host's world came but was not
    loaded yet when it hosts next (its driver stood still through its tries) loads that world as the match's and starts the
    lockstep again from its net tick, as at the change, and the players that come back get it
    (`APlayerWhoseWorldCameButIsNotLoadedHostsNextAndTheMatchGoesOn`); it takes no load of its own before.
  - **Two machines that still disagree for a moment**: a machine that was slow (its machine stood still during its tries) hosts
    later than one after it, which then reaches it and gives way (`ALateNextHostIsJoinedByTheOneThatHostedBeforeIt`); the old host
    that was only slow (its machine stood still longer than the others' tries, and the player's wait as a host) is reached by the
    player that hosted, which comes back to it with its slot kept (`AHostThatWasOnlySlowGetsItsPlayerBack`). A player that was
    back with the machine that gives way, or still on its way to it, goes to the host it names at once.

  **A partition** (two groups that cannot reach each other) [the rule; the maintainer's policy]: each group walks to its own first
  player, which tries the others for 60 s; when none answered, it says so ("the players before this one in the order were not
  reached: the match goes on here without them") and goes on as the host of its group, and the missing leave after their 60 s
  with the leave letter. So the match has two hosts while the groups cannot reach each other, and after they can again for at
  most one try's interval (`timeClientWaitsFailed`, 4 s) and a connection: then the later host in the order reaches the earlier
  one, gives way (rule 3), and its group takes the earlier host's world. What the later group played on its own since the split
  is discarded; the earlier host's group loses nothing. A group that gives way only after the earlier host's 60 s for its players
  is refused there (`!COULD NOT RECONNECT`) and its sessions end, so after those 60 s the two matches do not join again and neither
  goes on as a second host of this one. Two worlds run between the split and the giving way: neither the tests nor the soak
  exclude such a passing divergence, the rule ends it.

  Measured (`RejoinTests.APartitionThatHealsWithinTheWayBackEndsWithOneHostAndTheOldHostsWorld`, three machines on
  MP_4P_icicles over UDP on 127.0.0.1, the drivers unpaced; the game's times with `SADK_NET_GAME_TIMES=1`: the sockets' and the
  reconnector's defaults):

  | Cut off | Times | Second host after the cut | Heal | One host after the heal | Every machine in step after the heal | Discarded |
  |---|---|---|---|---|---|---|
  | the old host | tests' | 2.3 s | 1.5 s later | 0.01 s | 0.44 s | the players' group: 1.8 s of its own play |
  | the old host | game's | 29.0 s (the players' tries) | 10 s later | 0.50 s | 3.8 to 4.1 s | the players' group: 10.7 to 11.1 s of its own play |
  | the last player | tests' | 6.0 s | 1.5 s later | 0.01 s | 0.21 s | nothing: both groups waited for their dropped players |
  | the last player | game's | 77.0 s (its tries of the old host, then of the player before it) | at once | 0.50 s | 3.5 s (the two others) | the lone player: refused, its session ended |

  At the game's times a lone player hosts only after its whole walk, later than the old host's 60 s for it (counted from the drop
  it noticed 8 s after the cut): it can only come back as a player before that, while it still tries the old host. The old host's
  machine lost nothing in every case. Under the network soak's loss the old host's cut ended with two hosts until a giving-way
  host waited for its players' acknowledgements (rule 3 above): a player whose copy of `HostMoves` was lost hosted alone.

A resynced player's command log begins at the resync and says so (`CommandLog.StartTick`, as every log of a world loaded from a
save): its replay runs from the host's save of that tick (`WorldInputs.Save`) and is refused without it, never run from the map; the
host's log is whole.

Known limits: the next host of a lobby game is
reached only directly (its address as the old host saw it, or its own network's) [TODO: the lobby passes the running match's game
to the next host, which registers at the rendezvous (`HOST`), and the players climb the ladder to it; designed in
docs/known-bugs.md "Multiplayer: what milestone 4 leaves open"].

**Who may send what** (`NetSession.Senders.cs`). The original trusts the sender net id and slot an event carries
(`HandleEvent` S 0040e560) and merges a client's package unchecked (S 0040e0d0); every honest peer would apply a forgery alike, so
the lockstep could not see it. The remake takes the sender from the link: the host's link knows each connection, and a client
hears every other peer through the host, which stamps the sender. Then:

- **Events on the immediate channel** pass one table, event type to permitted sender (`NetSession.SenderOf`): *the host* (the game
  information and its start, loading and restart forms, the user list, a leaver's 0x3000b, the net tick length, a kick, the resync
  hold, the peer list, the rejoin keys), *a slot's holder* (the room choices, ready, loaded, chat, a net tick's check, the leave, the state
  hashes, the resync answers, its rejoin key), or *any connection* (the join request, a returning player's 0x3000e). A slot holder's
  event gets the slot of its connection as its sender slot, whatever it says, and a GUID it gives as its own must be the slot's.
  What the table refuses is dropped with an error notice.
- **A client's package** keeps only what that client may send for its own slot: commands written with that sender slot, and its own
  check. A command in another slot's name, a command only the host's session queues (0x2002B, the leaver's castle), any other
  event, and everything from an event that does not read on are left out; the rest of the package, and every other player's,
  runs. An honest package is merged as it came, so honest matches run as before.
- **A returning player proves its slot** with a secret it made for the session (`RejoinEvent.Secret`), not with its GUID, which
  every game information carries. Once it holds a slot, a player sends the host the key of the secret (the first 16 bytes of its
  SHA-256, `NetEventIds.RejoinKey`); the host sends every player's key to everyone (`RejoinKeys`), so whoever hosts after a host
  change checks a returning player too. The secret itself goes only to the host the player comes back to. A join request takes a
  slot by its GUID only while nobody holds it and before the match loads; in the match the way back is 0x3000e with the secret.
- **Commands on the player's own things** check the owner in core.game (`VillageCommandChecks.Owned`: the village, barracks,
  soldier-kind and sacrifice commands; the ship-route commands and navalcombatfix's invasion refuse a player that is not the
  sender), each named as a fix of the original's executor. A command that names another player's building on purpose (an attack)
  checks only that it exists. Flag and street removals still check no owner (an open decision, `docs/known-bugs.md`).
- **A mod's session message** (below) names its sender's slot by the connection whatever its type's policy; its policy (the
  host, a slot's holder, any connection) is checked as the table's.
- **Bytes from a peer** are checked before they are allocated: an asset's or a resync's unpacked length (at most 1 GiB and 1024
  times its packed size, `AssetWire.Unpack`), assetshare's messages (a short one is dropped), and the fetcher takes answers from
  the host only.

**A player who leaves** [implemented] (`NetSession.Leave.cs`). The host queues the leaver command (`PlayerLeftCommand`, the
original's 0x2002B, base game `core.game.playerleft`: the leaver's castle is removed, the victory rule eliminates the player)
once per leave, the registry's command of that id made with the player index and written as every command is. What the world
does for a leaver is that command's handler stack, the rule slot of a leaver (mod-api.md api-42 `session.playerLeft`): a mod's
`[SlotImplementation("core.game.playerleft")]` layer (`CommandHandler<PlayerLeft>`) replaces or wraps the base rule (a computer
takes over, the settlement goes to the allies) and runs on every peer at the same tick (`LockstepTests`
`AModsLayerOnTheLeaverCommandRunsOnEveryPeer`).

**Session messages** [implemented] (`SessionMessages.cs`, `NetSession.Messages.cs`). A mod adds messages of its own to the
session: a record and who may send it (`EventSender`), registered under a name in `SessionMessages.Registry`
(`engine.sessionMessages`, mods.md §14.5). A session takes the registry's entries when it is made
(`NetSessionOptions.Messages`); both ends of a session have equal mod sets (the join's content hash), so they know the same
names. On the wire a message is the remake's event class `0x5adc0301` with the FNV-1a hash of its name as its type and the
record's fields as one block (`RecordShape`, as a command's: a field added at the end with a default reads from an older
peer); only the immediate channel carries it, never a tick package. `ISessionMessages` sends it to everyone (the sender
included) or to one slot's player and hands what arrives to the handlers on the session's event thread, with the sender's
slot from the link; a network match offers it in its services (`MatchContext.Services`, the base part
`core.game.session`). A message whose sender its policy refuses, or of a name a peer does not know, is dropped with a
notice. What changes the game stays a command.

## 6. The lockstep check

The lockstep rules (the original's, network-session.md §3.7), the join gates, the room, the match setup and identity, the save
format, the lobby's login and game list and the chat stay the original's. What a net tick carries to show that the peers' worlds
agree is the remake's own [the maintainer's design, 2026-12-17; implemented]:

- **The check of a net tick** (`NetTickCheck`, `World.ComputeNetTickCheck`), taken by the tick driver when the net tick begins
  (after the boundary's commands, before the tick's systems, sim-boundary.md §4.1): the random generator's state, the unique id
  counter, and the state hash of one **part** of the world, the parts in turn: part `n mod N` at net tick `n`, so a whole table of
  the parts' hashes passes every `N` net ticks. The parts (`World.CheckParts`) are `world` (the tick, the generator's state and
  seed, the session's speed and net tick length, the id counter and what the match's mods and settings add) and every system of
  the match, by its id in ordinal order: a mod's system as any other, and the order does not depend on the order the mods
  registered in. A system's part hash is its `WriteState` with its `[Saved]` members (`World.ComputePartHash`), the value
  `World.ComputeStateHashes` reports for it (whose `world` entry leaves out what the match's mods and settings add).
- **Pieces.** A system whose state is too large to hash in one net tick gives it in pieces (`SimSystem.StatePieces`,
  `WriteStatePiece`), each a part of its own named `<id>/<piece>`; together the pieces hold what `WriteState` holds, the
  `[Saved]` members with piece 0. The base game splits five: the computer players a piece per slot and one for their shared
  maps (`core.game.ai/0` .. `/8`), the map's grids a piece per 65,536 cells, the doodads, the resources and the directions a
  piece per 262,144 cells (`SimSystem.PiecesByMapArea`; each piece a share of every grid or list, `SimSystem.PieceRange`). On
  MP_6P_ship_ahoi the base game has 35 parts, on a 1024 x 1024 map 59.
- **What it replaces.** The original's checksum, `nGame::System::ComputeChecksum` S 00784080 (logic-core.md §3.6: the generator,
  nine systems' records and the id counter, written whole every net tick, also offline), whose records were the largest cost of
  a tick on a late save. The remake plays only with remakes (§8), so neither its coverage nor its form is kept; its records stay
  the first part of those systems' state hashes (`SimSystem.WriteChecksum`).
- **How soon a difference shows.** A difference in the generator or the counter at the net tick it is taken (nearly every
  divergence moves one of them within a tick or two); a difference that stays in a part's state at the part's next turn, at most
  `N − 1` net ticks later. The check goes with the outgoing package and is compared where the original compares its checksum,
  two net ticks after it was taken (§3.7). A part whose hash differed keeps the match out of sync until its next turn agrees
  or a resync brings the host's world. Measured over the loopback (`LockstepTests.EveryPartsDifferenceIsSeenWithinOneRoundOfTheParts`,
  every part, the generator and the counter played as parted from net tick 30) and between two processes (headless
  `--desync-at=<tick>:<part>`).
- **A difference** holds the match and resyncs it (§5). The notice in the log names what differs (`NetTickCheck.Difference`: the
  random generator, the unique id counter, or the part by its name, with both values); the player's letter keeps the original's
  text and names it after it (`!DESYNC DETECTED (core.game.village)`). The peers then exchange the state hashes of every part at
  that net tick, and the report of the systems that differ goes to the log and, when it names others, to a second letter.
- **The cost** (Release, the processor capped, `silent`; headless `world ... --hash-cost` prints each part's, and a run tick by
  tick its tick times with the part in turn, `--no-check` the same run without the checks). The late Ship Ahoi save (six
  players, tick 12,000, 1,000 ticks): 2.1 ms a tick with the checks, 1.7 ms without; the original's checksum took 2.9 ms every
  net tick. A 1024 x 1024 map with six computer players (3,000 ticks from the start): the slowest part 1.6 ms (a computer
  player's piece), 0.7 ms on the mean; the run 1.9 ms a tick where the original's checksum made it 13.7 ms. The whole state
  hash, which the check no longer takes, costs 5.5 ms on the late save and 50 ms on the large map.
- **The command log and replays** keep each net tick's check (format 11), the tick the log's world began at and the end's state
  hash; a replay compares the checks net tick
  by net tick and names what differs. A log of format 1 to 10 is read for its header and its commands, not for its checksums (the
  original's form): a replay of it runs unproven (`ReplayResult.Proven`, headless `replay` says so).
- **Protocol** `0x5adc0008`: a peer of another version is refused at the join's first gate (`!VERSION MISMATCH`).

## 7. Tests

- The session over `LoopbackHub`; the UDP link on 127.0.0.1 with the node's simulated loss (`UdpLockstepTests`): a match with 15 %
  loss ends with the checks of one without; a real map over 10 % loss stays in sync.
- The ladder against a rendezvous of the lobby's protocol (`LadderTests`); the lobby's own tests run its Python server
  (`lobby/tests/test_rendezvous.py`).
- Assetshare (`AssetShareTests`): over a lossy link, a broken transfer resumed, a mod that arrives as the same mod, a forbidden one.
- Resync, reconnect and the host change on real maps (`RejoinTests`): both sides of a partition with its numbers (§5), another
  match on the old host's port, a player not back in its time; the UDP link's ways back by the match's identity
  (`UdpLinkMatchTests`: a try and a return answered only by a host of their match, a host of protocol 7, a late answer).
- Two peers whose ticks run on threads of their own, each by its own clock, with commands posted from both main threads at their own
  moments (`LockstepTests.TwoPeersOnThreadsOfTheirOwnStayEqual`, over the loopback): the same commands at the same ticks, the same
  check at every net tick, the session's events on the main thread only. [TODO: the game's own network match on the free-running
  thread between two machines, with a resync, a reconnect and a host change; `RejoinTests` drive the synchronous driver.]
- Saving and loading network matches (§9, `NetSaveTests` on a real map over UDP with three peers, `RoomSaveTests` over the
  loopback): every machine saves after the same tick and the saves hold one world; a room starts from a save, its humans take their
  players by name, the host swaps two, a human nobody takes becomes a computer player, and the match runs 560 ticks in lockstep; a
  network save loads offline with the other humans as computer players.
- Headless pairs and triples: `host` and `join` (`--lan`, `--loss`, `--rendezvous`, `--ladder`, `--desync-at`, `--cut-at`,
  `--die-at`), each ending with the sides' state hashes compared ("in sync, equal").
- NAT [TODO]: a harness with Linux network namespaces (two NATs and a public side with the lobby server) where root is available,
  or a live test between two homes. The rig and this machine share one LAN: they test direct and LAN, not NAT.

## 8. Decisions

Taken with the draft's recommended option (2026-12-13), confirmed by the maintainer (2026-12-19):

1. **Library**: LiteNetLib.
2. **LAN discovery and TinCatLink**: the remake's own LAN announcement; TinCatLink, the original's LAN records, S2TFTP and the
   TinCat reconnector removed.
3. **A lost player**: the match waits up to 60 s, then goes on without the slot.
4. **A desync**: the host resyncs the player, at most three times a match.
5. **The lobby server**: the echo, the address exchange and the relay in the community's lobby server (the maintainer's
   repository; the relay costs its bandwidth, and can be turned off).

## 9. Saving and loading network matches

Network matches take hours, so they are saved and continued. The original saves only offline: `nMenu::Game::LoadFromXml` S 005ecaf0
takes Save and Load out of the match's menu outside network role 0, `OnMenuComboSelected` S 005eb310 ignores them, and
`Autosave::Update` S 0078b040 runs only offline; its save code itself does not depend on the role (multiplayer-save.md "Why a
network match cannot save"). The remake takes the rules of the maintainer's mpsave mod for the original (sadk-resurrected
`docs/multiplayer-save.md`, `mods/mpsave/`), on the remake's own pieces where they are better.

**Saving.** The match's menu keeps Save in a network match, and Load for the machine that hosts it (the load into the running
match, below); the quick save key saves too, the quick load key is offline only. Each player's game writes
its own copy at a tick boundary (`CurrentMatch.SaveNow`: the simulation thread captures the world between two ticks and a worker
writes the file, sim-boundary.md §9); nobody else stops and the world is not changed. Two players' saves of one tick hold one world and differ only in the saving player's view (its own human local, the
others remote), as the mod found for the original.

**What a save carries for the session.** The remake's save part already holds what a continuation needs, so no section is added:
the start setup (per player index the kind as the saver saw it, the name of the human who had it, tribe, colour, team and computer
level; the map's path and content hash; the network flag, start resources, win condition, fog of war, net tick length, the lobby's
game seed) and the match identity (the mod set with versions, the match settings with their values). The session itself (slots,
pending packages) is not in a save, as in the original.

**Autosave in network matches.** Every game saves after the same ticks, each into its own saves folder, so whoever hosts the match
again has the file (the mod's rule). The interval is the host's autosave setting in seconds of game time, carried in the room's
description (`SessionDescription.AutosaveSeconds`, the remake part of the game information); each game turns it into ticks with its
own tick interval (the same data on every game: the content hash guarantees it). After each tick that is a multiple of it the
driver stops before the next tick, as the lockstep's gate stops it (`SimHost.SaveEvery`, `SaveDue`), the game asks for the save
`Autosave <map> <h>h<mm>` (the game time of the state) with that tick as its gate, and the ticks go on as soon as the world is
captured (`SimHost.SaveTaken`), while the file is still being written; the newest six such files stay (pruned when a save is
reported written). Not at tick 0 and not at
the tick a match was loaded at. The offline autosave stays the original's (real time, the one file `Autosave`).

**A save in the room.** The original's room has no such control (`SetupGameDialog::SetupSession` S 004562d0 always writes map type
0); the remake adds a Load save button under Select Map (core.game's patch `patches/lobby-save.xml` of `lobbySetupGameDialog.xml`),
which opens the match's load panel (`menuLoadSave.xml`) over the player's saves. The host's choice:

1. The save's map becomes the room's the way a chosen map does (the room entry, assetshare for a player who lacks it or a mod of the
   set), and the room's slots become one human slot per human of the save (`NetSession.SetRoomSave`): the host first, the players
   already in the room in their slot order, then open slots; the save's computer players come with its world and take no slot. A
   save of the original's (no setup) or of a map the host does not have is refused. Start resources, win condition and fog are the
   save's, the room's combos are locked.
2. **Who plays which player** (`AssignSaveSeats`, on the host before every description it sends; the mod's `AssignByName`): the host's
   choice for a player stands (`SetSaveSeat`, the row's start position button cycles through the save's humans and swaps); then a
   playing human whose name equals a human of the save gets that player (byte for byte; a name two playing humans or two humans of
   the save share matches nobody); then a playing human keeps its slot's player when nobody took it; then the lowest free one (the
   mod refuses the load here; the remake's room always has one slot per human of the save, so one is free); the open slots take
   the rest. Each slot shows its player's tribe, colour and team; a joiner's own choices of them are ignored. No two slots share a
   player, so `FindSlotByPlayerIndex` S 00413380 finds the right one.
3. **A human nobody takes becomes a computer player.** Open slots do not hold the room back; at the loading start they are closed, and
   a human of the save no human slot holds (also one the host made a computer slot) is loaded as a computer player of the room's
   default level (`NetSession.FormerHumanLevel`, `SetupAi`'s 1), whose computer player is activated at the first tick
   (`ComputerPlayerSystem.ActivateFormerHumans`, `NAI::System::ActivatePlayer` S 00581c40 with its start position, as the mod does
   offline). The mod leaves such players without a controller in a network match; the remake gives them one.
4. **The start.** The host sends its file to every player on the file channel at the loading start, packed with Brotli as a
   resync's world (§5; frame 0x53, checked by its SHA-256 against the room's record); a player's own file of the same name is not
   used (the mod's rule 1). Each game loads it with its own seats (`NetSession.SeatSave`: its human local, the others remote, the
   names of who took them in the setup, its own copy of the map, the network flag also for an offline match's save) and its driver
   starts the lockstep at net tick 0 from the save's tick (`new SimHost` on the loaded world, the session's normal start). The
   loaded world's start setup carries those seats (`SaveGame.SeatedSetup`), so the continued match's saves hold each machine's own
   view and the names of who plays now, and the next room assigns them by name again. Nothing ran before, so no package state needs carrying,
   and the resync's resume is not needed. The mod loads into a running match instead (the original cannot start a network match
   from a save); the remake does both (below).

**A save loaded into the running match** (`NetSession.LoadIntoMatch`). The host takes a save of the match's map whose humans are the
match's humans (by player index), measured against the setup its running world was built on (a room's match has no setup in the
session's description: each machine built its own, `BuildRoomSetup`); anything else is refused. Every player is held as for a resync (§5, one round of it that the
resync limit does not count); at the boundary where the match holds, the host's driver loads the save with its own seats
(`MatchLoadWanted`), drives the loaded world from the same net tick at the match's speed (`SimHost.Resume` with the save's tick) and gives it as a save
to `ProvideMatchLoad`, which sends it to every player as a resync's world; each loads it with its own seats between the same two net
ticks and the lockstep goes on from the save's tick. The packages already merged for the next net ticks run on the loaded world on
every machine alike. Tested over the UDP link with three machines
(`NetSaveTests.TheHostLoadsASaveIntoTheRunningMatchAndEveryMachineGoesOnFromIt`). In the game the host's match menu keeps `!Load`
(the other players' menus have none, as the original's in a network match): the load panel's save goes to `core.game.net.load`
(`MatchView.LoadIntoMatch`; a save the session refuses is named in a message), and once every player is held the host's match is
built again from the save as a resynced player's is (`MatchView.MatchLoadRequested`, `ActiveNetworkMatch.LoadsIntoMatch`), which then
hands its loaded world to `ProvideMatchLoad`. The entry follows the host: a player who becomes the host (§5) gets `!Load` in its
menu, a host who stops being one loses it (`MatchView.HostingChanged`, `GameMenuWidget.OfferLoad`). A save made while a cinematic
played comes back with the cinematic's pause; the host ends it as a skipped cinematic, a command every machine runs. Run in the game
on 127.0.0.1 both ways: the game as the host with a headless player, and a headless host that loads (`--load-at`) with the game as
the player, which then becomes the host when the headless host ends (`--die-at`) and loads a save from its own menu; both sides go
on in sync.

**A network save loaded offline** (the load menu, Continue): the saving player stays the local human, every other human becomes a
computer player (`SaveGame.TakeOffline`, activated at the first tick as above), and the world runs offline (`MatchSetup.Network`
false, as the original's network mode is 0 then). The mod does this with `FormerHumans = ai` [live in the original 2026-10-12]; it
tells such a save by `MapInfo +0x1ec`, the remake by the setup's network flag, so a campaign map's kind-3 party is never touched.

The game information's remake part carries the room's save and the autosave interval (protocol `0x5adc0004` on).

A save whose map needs another mod set than the host's loaded one opens the room screen again in that set, and the host's choice of
the save goes with it (`LobbySetupGameDialog.PendingSaveFor`, the overlays' `save` parameter): the save is chosen again once the
room is open there (seen in the game: a LAN room on Steinfjord, a save of a map that requires the mod alchemy, the room open again
with the mod loaded and the save chosen).

Known limits: a player's statistics and messages are those of the machine that saved; the save a room started from is not offered
for a match already running. The lobby's referee sees a lobby match continued from a save as a new game (a new GameID: its chests
claimed anew, a new wager, a new match clock) [TODO: the save keeps the referee's GameID and the room sends it as the continued
one; the lobby server's part is designed in docs/known-bugs.md "Network saves"].

