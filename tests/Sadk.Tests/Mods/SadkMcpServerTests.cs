using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using SadkMcp;

namespace Sadk.Tests.Mods;

/// <summary>
/// sadk-mcp's protocol layer (<see cref="McpServer"/>): JSON-RPC over the Streamable HTTP transport, without the game.
/// </summary>
public sealed class SadkMcpServerTests
{
    static readonly McpTool echo = new("echo", "returns its argument",
        Schema.Object(("text", Schema.String("anything"), true)),
        a => Task.FromResult(new ToolResult(a.String("text"))));

    static readonly McpTool refuse = new("refuse", "refuses", Schema.Object(),
        _ => throw new ToolException("not now"));

    static McpServer Server(int port = 0) =>
        new(port == 0 ? 47801 : port, new[] { echo, refuse }, run => run(), "play well", "0.1.0", _ => { });

    static JsonObject Request(string method, JsonObject? p = null, int id = 1) =>
        new() { ["jsonrpc"] = "2.0", ["id"] = id, ["method"] = method, ["params"] = p ?? new JsonObject() };

    [Fact]
    public async Task InitializeAnswersTheAskedRevisionOrTheNewest()
    {
        var server = Server();
        var known = await server.Handle(Request("initialize", new JsonObject { ["protocolVersion"] = "2025-03-26" }));
        Assert.Equal("2025-03-26", known!["result"]!["protocolVersion"]!.GetValue<string>());
        Assert.Equal("play well", known["result"]!["instructions"]!.GetValue<string>());
        Assert.NotNull(known["result"]!["capabilities"]!["tools"]);
        var unknown = await server.Handle(Request("initialize", new JsonObject { ["protocolVersion"] = "1999-01-01" }));
        Assert.Equal(McpServer.ProtocolVersions[0], unknown!["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task ListsTheToolsWithTheirSchemas()
    {
        var answer = await Server().Handle(Request("tools/list"));
        var tools = answer!["result"]!["tools"]!.AsArray();
        Assert.Equal(new[] { "echo", "refuse" }, tools.Select(t => t!["name"]!.GetValue<string>()));
        Assert.Equal("object", tools[0]!["inputSchema"]!["type"]!.GetValue<string>());
        Assert.Equal("text", tools[0]!["inputSchema"]!["required"]![0]!.GetValue<string>());
    }

    [Fact]
    public async Task ACallReturnsTheToolsTextAndARefusalIsAToolError()
    {
        var server = Server();
        var ok = await server.Handle(Request("tools/call", new JsonObject { ["name"] = "echo", ["arguments"] = new JsonObject { ["text"] = "hi" } }));
        Assert.Equal("hi", ok!["result"]!["content"]![0]!["text"]!.GetValue<string>());
        Assert.False(ok["result"]!["isError"]!.GetValue<bool>());
        var refused = await server.Handle(Request("tools/call", new JsonObject { ["name"] = "refuse" }));
        Assert.True(refused!["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("not now", refused["result"]!["content"]![0]!["text"]!.GetValue<string>());
        var missing = await server.Handle(Request("tools/call", new JsonObject { ["name"] = "echo" }));
        Assert.True(missing!["result"]!["isError"]!.GetValue<bool>());
    }

    [Fact]
    public async Task UnknownMethodsAndToolsAreProtocolErrorsAndNotificationsGetNoAnswer()
    {
        var server = Server();
        Assert.Equal(-32601, (await server.Handle(Request("resources/list")))!["error"]!["code"]!.GetValue<int>());
        Assert.Equal(-32602, (await server.Handle(Request("tools/call", new JsonObject { ["name"] = "nope" })))!["error"]!["code"]!.GetValue<int>());
        Assert.Null(await server.Handle(new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }));
        Assert.NotNull((await server.Handle(Request("ping")))!["result"]);
    }

    [Theory]
    [InlineData("http://localhost:6274", true)]
    [InlineData("http://127.0.0.1", true)]
    [InlineData("https://[::1]:8080", true)]
    [InlineData("http://evil.example", false)]
    [InlineData("null", false)]
    public void OnlyLocalPagesMayCall(string origin, bool allowed) => Assert.Equal(allowed, McpServer.IsLocalOrigin(origin));

    [Fact]
    public async Task ServesTheEndpointOverHttp()
    {
        int port = FreePort();
        using var server = Server(port);
        server.Start();
        using var http = new HttpClient();
        var body = new StringContent(Request("tools/call", new JsonObject { ["name"] = "echo", ["arguments"] = new JsonObject { ["text"] = "über" } })
            .ToJsonString(), Encoding.UTF8, "application/json");
        var response = await http.PostAsync(server.Endpoint, body);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var answer = JsonNode.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("über", answer!["result"]!["content"]![0]!["text"]!.GetValue<string>());
        // a notification is accepted without a body; the event stream is not offered; another origin is refused
        var note = await http.PostAsync(server.Endpoint, new StringContent("""{"jsonrpc":"2.0","method":"notifications/initialized"}""", Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.Accepted, note.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.GetAsync(server.Endpoint)).StatusCode);
        var foreign = new HttpRequestMessage(HttpMethod.Post, server.Endpoint) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        foreign.Headers.Add("Origin", "http://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.SendAsync(foreign)).StatusCode);
    }

    static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        int port = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return port;
    }
}
