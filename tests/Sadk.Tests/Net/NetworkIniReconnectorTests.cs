using System.Text;
using Sadk.Session.Net;

namespace Sadk.Tests.Net;

/// <summary>
/// <c>network.ini [Reconnector]</c> as the original reads it (network-session.md §6): floats with their leading number, the code's
/// defaults for a key the file lacks.
/// </summary>
public sealed class NetworkIniReconnectorTests
{
    [Fact]
    public void TheReconnectorsWaitsAreReadAsTheOriginalReadsThem()
    {
        var text = "[Basics]\r\ngamePort = 5479\r\n\r\n[Reconnector]\r\ntimeHostWaitForClients = 12.5\r\ntimeClientWaits\t= 2.0x\r\ntimesClientRetries = 7\r\n\r\n[Lobby]\r\nurl = \"x\"\r\n";
        var ini = NetworkIni.Parse(Encoding.Latin1.GetBytes(text));
        Assert.Equal(12.5, ini.Reconnector.HostWaitForClients);
        Assert.Equal(2.0, ini.Reconnector.ClientWaits);
        Assert.Equal(7, ini.Reconnector.ClientRetries);
        // no key: the code's default
        Assert.Equal(4.0, ini.Reconnector.ClientWaitsFailed);
        Assert.Equal(new ReconnectorTimes(), NetworkIni.Parse(Encoding.Latin1.GetBytes("[Basics]\r\n")).Reconnector);
    }
}
