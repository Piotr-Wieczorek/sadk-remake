using Sadk.Engine.Simulation;
using Sadk.Session.Net;
using Sadk.Tests.Simulation;
using Xunit;

namespace Sadk.Tests.Session;

/// <summary>
/// A client finds the session's map by its GUID (case 0x30003 of <c>HandleEvent</c> S 0040e560, network-session.md §3.6 step
/// 3; <c>GameFile_FindMapByGuidAnyType</c> S 005ac2f0), over the in-process loopback.
/// </summary>
public sealed class SessionMapTests
{
    static readonly CommandRegistry Commands = new();
    static readonly NetGuid Steinfjord = new(new Guid("0f1e2d3c-4b5a-6978-8796-a5b4c3d2e1f0"));

    static void PumpUntil(Func<bool> done, params NetSession[] sessions)
    {
        for (int i = 0; i < 200 && !done(); i++)
            foreach (var s in sessions) s.Pump();
        Assert.True(done(), "the session did not reach the expected state");
    }

    static (NetSession Host, NetSession Client) Room(Func<NetGuid, string?> findMap, string hostMapName = "maps/MP_2P_steinfjord.sadkmap")
    {
        var hub = new LoopbackHub();
        var host = NetSession.HostRoom(hub.Host(), Commands, new NetSessionOptions { Name = "host", PingSeconds = null }, hostMapName, Steinfjord, maxPlayers: 2);
        var client = NetSession.Join(hub.Join(), Commands, new NetSessionOptions { Name = "client", PingSeconds = null, FindMap = (guid, _) => findMap(guid) });
        return (host, client);
    }

    [Fact]
    public void AClientTakesTheNameOfItsOwnMapWithTheSessionsGuid()
    {
        var asked = new List<NetGuid>();
        var (host, client) = Room(g => { asked.Add(g); return g == Steinfjord ? "MP_2P_steinfjord_local" : null; });
        using (host)
        using (client)
        {
            PumpUntil(() => client.LocalSlot == 1, host, client);
            Assert.Null(client.Failure);
            Assert.Equal("MP_2P_steinfjord_local", client.Description.MapName);
            Assert.All(asked, g => Assert.Equal(Steinfjord, g));
            // the host keeps its own name; it runs no lookup
            Assert.Equal("maps/MP_2P_steinfjord.sadkmap", host.Description.MapName);
        }
    }

    [Fact]
    public void AClientWithoutTheMapKicksItselfWithMapNotExisting()
    {
        var (host, client) = Room(_ => null);
        using (host)
        using (client)
        {
            PumpUntil(() => client.Failure is not null, host, client);
            Assert.Equal(NetSession.MapNotExisting, client.Failure);
            Assert.Contains(client.Notices, n => n.Kind == SessionNoticeKind.Kicked && n.Text == "<!You were kicked!> - !MAP NOT EXISTING");
        }
    }

    [Fact]
    public void LookingAgainAtEveryGameInformationKicksAClientWhoseMapGoes()
    {
        bool present = true;
        var (host, client) = Room(g => present && g == Steinfjord ? "MP_2P_steinfjord" : null);
        using (host)
        using (client)
        {
            PumpUntil(() => client.LocalSlot == 1, host, client);
            Assert.Null(client.Failure);
            present = false;
            // a new game information (a changed setting) runs the lookup again
            Assert.True(host.SetGameSettings("maps/MP_2P_steinfjord.sadkmap", Steinfjord, 2, 1, 1, 0));
            PumpUntil(() => client.Failure is not null, host, client);
            Assert.Equal(NetSession.MapNotExisting, client.Failure);
        }
    }

    [Fact]
    public void AMapToFetchFromTheHostEmptiesTheNameInsteadOfAKick()
    {
        var (host, client) = Room(_ => null);
        using (host)
        using (client)
        {
            // the description that reaches the client first already asks for the map from the host: type 3, fetch set
            Assert.True(host.SetGameSettings("MP_user", Steinfjord, 2, 2, 1, 0, mapFileType: 3, fetchMapFromHost: true));
            PumpUntil(() => client.LocalSlot == 1, host, client);
            Assert.Null(client.Failure);
            Assert.Equal("", client.Description.MapName);
        }
    }

    [Fact]
    public void AnInstalledMapIsFoundByTheGuidInItsHeader()
    {
        if (!MatchKit.Available) return;
        var map = MatchKit.Map("MP_2P_steinfjord");
        Assert.True(map.Map.Info.GuidValid);
        var found = MatchMaps.FindByGuid(MatchKit.Vfs, new Guid(map.Map.Info.Guid));
        Assert.NotNull(found);
        Assert.Equal(map.Ref.Path, found!.Path);
        Assert.Equal("MP_2P_steinfjord", found.Name);
        Assert.Null(MatchMaps.FindByGuid(MatchKit.Vfs, Steinfjord.Value));
        Assert.Null(MatchMaps.FindByGuid(MatchKit.Vfs, Guid.Empty));
    }
}
