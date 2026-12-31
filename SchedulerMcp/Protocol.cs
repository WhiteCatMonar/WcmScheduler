using System.Reflection;
using System.Text.Json;

internal sealed class Protocol(Workspace workspace)
{
    private enum Phase { Initial, Negotiated, Ready }
    private static readonly string ProductVersion = typeof(Protocol).Assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;
    private Phase phase;
    private static readonly JsonSerializerOptions Payload = new(JsonSerializerDefaults.Web);

    public string? Handle(string line)
    {
        JsonElement message;
        try { message = JsonSerializer.Deserialize<JsonElement>(line); }
        catch (JsonException) { return Error(null, -32700, "Parse error"); }

        if (message.ValueKind != JsonValueKind.Object || !Text(message, "jsonrpc", out var version) ||
            version != "2.0" || !Text(message, "method", out var method))
            return Error(null, -32600, "Invalid Request");

        var hasId = message.TryGetProperty("id", out var id);
        if (hasId && id.ValueKind != JsonValueKind.String &&
            (id.ValueKind != JsonValueKind.Number || !id.TryGetInt64(out _)))
            return Error(null, -32600, "Invalid request ID");
        var hasParams = message.TryGetProperty("params", out var args);
        var valid = !hasParams || args.ValueKind == JsonValueKind.Object;
        if (!hasId)
        {
            if (valid && method == "notifications/initialized" && phase == Phase.Negotiated)
                phase = Phase.Ready;
            return null;
        }
        if (!valid) return Error(id, -32602, "Expected params object");

        if (method == "ping") return Result(id, new { });
        if (method == "initialize")
        {
            if (phase != Phase.Initial) return Error(id, -32600, "Already initialized");
            if (!Text(args, "protocolVersion", out var requested) ||
                !args.TryGetProperty("capabilities", out var capabilities) || capabilities.ValueKind != JsonValueKind.Object ||
                !args.TryGetProperty("clientInfo", out var client) || !Text(client, "name", out _) || !Text(client, "version", out _))
                return Error(id, -32602, "Expected protocolVersion, capabilities and clientInfo");
            phase = Phase.Negotiated;
            return Result(id, new
            {
                protocolVersion = requested is "2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25"
                    ? requested : "2025-06-18",
                capabilities = new { tools = new { listChanged = false } },
                serverInfo = new { name = "WcmScheduler", version = ProductVersion }
            });
        }

        if (phase != Phase.Ready) return Error(id, -32002, "Server not initialized");
        if (method == "tools/list") return Result(id, new { tools = Tools.All });
        if (method != "tools/call") return Error(id, -32601, "Method not found");
        if (!Text(args, "name", out var name) || Tools.All.SingleOrDefault(t => t.name == name) is not { } tool)
            return Error(id, -32602, "Unknown or missing tool name");
        var fields = args.TryGetProperty("arguments", out var supplied) ? supplied : JsonSerializer.SerializeToElement(new { });
        if (fields.ValueKind != JsonValueKind.Object) return Error(id, -32602, "Expected arguments object");
        try
        {
            var data = workspace.Call(tool, fields);
            return ToolResult(id, JsonSerializer.Serialize(data, Payload), false);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or FormatException
            or IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
        {
            return ToolResult(id, ex.Message, true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return Error(id, -32603, "Internal error");
        }
    }

    private static bool Text(JsonElement obj, string key, out string text)
    {
        text = "";
        if (obj.ValueKind != JsonValueKind.Object || !obj.TryGetProperty(key, out var value) ||
            value.ValueKind != JsonValueKind.String) return false;
        text = value.GetString()!;
        return !string.IsNullOrWhiteSpace(text);
    }

    private static string ToolResult(JsonElement id, string text, bool isError) =>
        Result(id, new { content = new[] { new { type = "text", text } }, isError });

    private static string Result(JsonElement id, object result) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, result });

    private static string Error(JsonElement? id, int code, string message) =>
        JsonSerializer.Serialize(new { jsonrpc = "2.0", id, error = new { code, message } });
}
