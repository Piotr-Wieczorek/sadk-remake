using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace SadkMcp;

/// <summary>
/// A tool of the server: its name, the description the agent reads, the JSON schema of its arguments and the code that runs
/// it. The code runs on the game's main thread (<see cref="McpServer"/>'s dispatcher), between two frames.
/// </summary>
public sealed record McpTool(string Name, string Description, JsonObject InputSchema, Func<JsonObject, Task<ToolResult>> Run);

/// <summary>
/// What a tool answers: a text for the agent (usually JSON) and whether the call failed.
/// </summary>
public sealed record ToolResult(string Text, bool IsError = false)
{
    public static ToolResult Json(JsonNode? node) => new(node?.ToJsonString() ?? "null");
    public static ToolResult Error(string text) => new(text, true);
}

/// <summary>
/// The MCP server (Model Context Protocol, revision 2025-06-18): the Streamable HTTP transport on one endpoint,
/// <c>http://127.0.0.1:&lt;port&gt;/mcp</c>, answering every request with a single JSON response (no event stream: a <c>GET</c>
/// gets 405, as the transport allows). It speaks JSON-RPC 2.0 with the methods <c>initialize</c>, <c>ping</c>,
/// <c>tools/list</c> and <c>tools/call</c>; notifications are taken with 202. It listens on the loopback address only and
/// refuses a request whose <c>Origin</c> is not a local page (the transport's rule against DNS rebinding).
/// <para>
/// The listener runs on its own threads; every tool call is handed to <c>dispatch</c>, which runs it on the game's main thread
/// and hands back its result.
/// </para>
/// </summary>
public sealed class McpServer : IDisposable
{
    /// <summary>
    /// The protocol revisions the server speaks, newest first; an <c>initialize</c> asking for another gets the newest.
    /// </summary>
    public static IReadOnlyList<string> ProtocolVersions { get; } = new[] { "2025-06-18", "2025-03-26", "2024-11-05" };


    readonly HttpListener listener = new();
    readonly IReadOnlyList<McpTool> tools;
    readonly Func<Func<Task<ToolResult>>, Task<ToolResult>> dispatch;
    readonly string instructions;
    readonly string version;
    readonly Action<string> log;
    readonly CancellationTokenSource stop = new();

    /// <param name="port">the loopback port</param>
    /// <param name="tools">the tools offered</param>
    /// <param name="dispatch">runs a tool call on the game's main thread</param>
    /// <param name="instructions">the server's instructions, which the client hands its agent</param>
    /// <param name="version">the mod's version, the server's</param>
    /// <param name="log">where the server reports</param>
    public McpServer(int port, IReadOnlyList<McpTool> tools, Func<Func<Task<ToolResult>>, Task<ToolResult>> dispatch, string instructions,
        string version, Action<string> log)
    {
        this.tools = tools;
        this.dispatch = dispatch;
        this.instructions = instructions;
        this.version = version;
        this.log = log;
        Port = port;
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
    }

    public int Port { get; }

    /// <summary>
    /// The endpoint an MCP client is given.
    /// </summary>
    public string Endpoint => $"http://127.0.0.1:{Port}/mcp";

    public void Start()
    {
        listener.Start();
        _ = Task.Run(Accept);
    }

    async Task Accept()
    {
        while (!stop.IsCancellationRequested)
        {
            HttpListenerContext context;
            try { context = await listener.GetContextAsync(); }
            catch (Exception e) when (e is HttpListenerException or ObjectDisposedException or InvalidOperationException)
            {
                if (!stop.IsCancellationRequested) log($"listener stopped: {e.Message}");
                return;
            }
            _ = Task.Run(() => Serve(context));
        }
    }

    async Task Serve(HttpListenerContext context)
    {
        var request = context.Request;
        var response = context.Response;
        try
        {
            if (request.Headers["Origin"] is { Length: > 0 } origin && !IsLocalOrigin(origin))
            {
                await Reply(response, 403, null);
                return;
            }
            if (request.Url?.AbsolutePath.TrimEnd('/') != "/mcp")
            {
                await Reply(response, 404, null);
                return;
            }
            if (request.HttpMethod != "POST")
            {
                response.AddHeader("Allow", "POST");
                await Reply(response, 405, null);
                return;
            }
            string body;
            using (var reader = new StreamReader(request.InputStream, Encoding.UTF8)) body = await reader.ReadToEndAsync();
            JsonNode? message;
            try { message = JsonNode.Parse(body); }
            catch (JsonException e)
            {
                await Reply(response, 400, ErrorResponse(null, -32700, $"parse error: {e.Message}"));
                return;
            }
            if (message is JsonArray batch)
            {
                // the batches of revisions before 2025-06-18
                var answers = new JsonArray();
                foreach (var m in batch)
                    if (m is JsonObject o && await Handle(o) is { } a) answers.Add(a);
                await Reply(response, answers.Count == 0 ? 202 : 200, answers.Count == 0 ? null : answers);
                return;
            }
            if (message is not JsonObject single)
            {
                await Reply(response, 400, ErrorResponse(null, -32600, "invalid request"));
                return;
            }
            var answer = await Handle(single);
            await Reply(response, answer is null ? 202 : 200, answer);
        }
        catch (Exception e)
        {
            log($"request failed: {e}");
            try { await Reply(response, 500, ErrorResponse(null, -32603, e.Message)); }
            catch (Exception) { /* the client went away */ }
        }
    }

    /// <summary>
    /// A local page's origin: <c>http(s)://localhost</c>, <c>127.0.0.1</c> or <c>[::1]</c>, any port.
    /// </summary>
    public static bool IsLocalOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var u) && (u.IsLoopback || u.Host is "localhost" or "127.0.0.1" or "[::1]");

    static async Task Reply(HttpListenerResponse response, int status, JsonNode? body)
    {
        response.StatusCode = status;
        if (body is not null)
        {
            var bytes = Encoding.UTF8.GetBytes(body.ToJsonString());
            response.ContentType = "application/json";
            response.ContentLength64 = bytes.Length;
            await response.OutputStream.WriteAsync(bytes);
        }
        response.Close();
    }

    /// <summary>
    /// One JSON-RPC message: the response to a request, null for a notification (or a response the client sent).
    /// </summary>
    public async Task<JsonObject?> Handle(JsonObject message)
    {
        var id = message["id"]?.DeepClone();
        var method = message["method"]?.GetValue<string>();
        if (method is null) return id is null ? null : ErrorResponse(id, -32600, "a request needs a method");
        if (id is null) return null;
        var parameters = message["params"] as JsonObject ?? new JsonObject();
        try
        {
            return method switch
            {
                "initialize" => Result(id, Initialize(parameters)),
                "ping" => Result(id, new JsonObject()),
                "tools/list" => Result(id, new JsonObject { ["tools"] = new JsonArray(tools.Select(Describe).ToArray<JsonNode?>()) }),
                "tools/call" => Result(id, await Call(parameters)),
                _ => ErrorResponse(id, -32601, $"no method {method}"),
            };
        }
        catch (McpError e)
        {
            return ErrorResponse(id, e.Code, e.Message);
        }
    }

    JsonObject Initialize(JsonObject p)
    {
        var asked = p["protocolVersion"]?.GetValue<string>();
        return new JsonObject
        {
            ["protocolVersion"] = asked is not null && ProtocolVersions.Contains(asked) ? asked : ProtocolVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "sadk", ["title"] = "The Settlers: Rise of Cultures (remake)", ["version"] = version },
            ["instructions"] = instructions,
        };
    }

    static JsonObject Describe(McpTool t) => new()
    {
        ["name"] = t.Name,
        ["description"] = t.Description,
        ["inputSchema"] = t.InputSchema.DeepClone(),
    };

    async Task<JsonObject> Call(JsonObject p)
    {
        var name = p["name"]?.GetValue<string>() ?? throw new McpError(-32602, "tools/call needs a name");
        var tool = tools.FirstOrDefault(t => t.Name == name) ?? throw new McpError(-32602, $"no tool {name}");
        var arguments = p["arguments"] as JsonObject ?? new JsonObject();
        ToolResult result;
        try { result = await dispatch(() => tool.Run(arguments)); }
        catch (ToolException e) { result = ToolResult.Error(e.Message); }
        catch (Exception e)
        {
            log($"tool {name} failed: {e}");
            result = ToolResult.Error($"{e.GetType().Name}: {e.Message}");
        }
        return new JsonObject
        {
            ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = result.Text }),
            ["isError"] = result.IsError,
        };
    }

    static JsonObject Result(JsonNode id, JsonNode result) => new() { ["jsonrpc"] = "2.0", ["id"] = id, ["result"] = result };

    static JsonObject ErrorResponse(JsonNode? id, int code, string text) => new()
    {
        ["jsonrpc"] = "2.0",
        ["id"] = id,
        ["error"] = new JsonObject { ["code"] = code, ["message"] = text },
    };

    public void Dispose()
    {
        stop.Cancel();
        try { listener.Stop(); }
        catch (ObjectDisposedException) { }
        listener.Close();
    }
}

/// <summary>
/// A protocol error with its JSON-RPC code.
/// </summary>
public sealed class McpError(int code, string message) : Exception(message)
{
    public int Code { get; } = code;
}

/// <summary>
/// A tool's refusal the agent should read (a bad argument, an action the game screen does not offer now): the call's result
/// with <c>isError</c>, not a protocol error.
/// </summary>
public sealed class ToolException(string message) : Exception(message);
