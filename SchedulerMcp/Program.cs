using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

if (args.Length != 1 || !File.Exists(args[0]) || !args[0].EndsWith(".json", StringComparison.OrdinalIgnoreCase)
    || args[0].EndsWith(".edit.json", StringComparison.OrdinalIgnoreCase))
{
    Console.Error.WriteLine("Usage: SchedulerMcp.exe <existing formal workspace.json>");
    return 2;
}

Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
var workspace = new Workspace(Path.GetFullPath(args[0]));
bool initialized = false;
while (Console.ReadLine() is { } line)
{
    JsonNode? id = null;
    void Write(object result) => Console.WriteLine(JsonSerializer.Serialize(result));
    void Error(int code, string message) => Write(new { jsonrpc = "2.0", id, error = new { code, message } });
    try
    {
        var request = JsonNode.Parse(line)?.AsObject();
        if (request?["jsonrpc"]?.ToString() != "2.0" || request["method"] is not JsonValue)
        {
            Error(-32600, "Invalid Request");
            continue;
        }
        var method = request["method"]!.GetValue<string>();
        id = request["id"];
        if (id == null) continue;
        var parameters = request["params"]?.AsObject() ?? new JsonObject();
        object result;
        switch (method)
        {
            case "initialize":
                var version = parameters["protocolVersion"]?.ToString();
                result = new
                {
                    protocolVersion = version is "2024-11-05" or "2025-03-26" or "2025-06-18" or "2025-11-25"
                        ? version : "2025-06-18",
                    capabilities = new { tools = new { listChanged = false } },
                    serverInfo = new { name = "WcmScheduler", version = "1.0.0" }
                };
                initialized = true;
                break;
            case "ping":
                result = new { };
                break;
            case "tools/list" when initialized:
                result = new { tools = Tools.All };
                break;
            case "tools/call" when initialized:
                var name = parameters["name"]?.GetValue<string>();
                if (!Tools.All.Any(t => t.name == name))
                {
                    Error(-32602, "Unknown tool");
                    continue;
                }
                try
                {
                    var data = workspace.Call(name!, parameters["arguments"]?.AsObject() ?? new JsonObject());
                    result = new { content = new[] { new { type = "text", text = JsonSerializer.Serialize(data) } }, isError = false };
                }
                catch (Exception ex)
                {
                    result = new { content = new[] { new { type = "text", text = ex.Message } }, isError = true };
                }
                break;
            default:
                Error(-32601, "Unknown method or not initialized");
                continue;
        }
        Write(new { jsonrpc = "2.0", id, result });
    }
    catch (JsonException) { Error(-32700, "Parse error"); }
    catch (Exception) { Error(-32602, "Invalid params"); }
}
return 0;

internal static class Tools
{
    internal record Schema(Dictionary<string, object> properties, string[] required,
        string type = "object", bool additionalProperties = false);
    internal record Tool(string name, string description, Schema inputSchema);

    private static Tool Define(string name, string description, string fields, string optional = "")
    {
        var required = fields.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var properties = new Dictionary<string, object>();
        foreach (var key in required.Concat(optional.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            properties[key] = key switch
            {
                "predecessors" => new { type = "array", items = new { type = "string", format = "uuid" }, uniqueItems = true },
                "percent" => new { type = "integer", minimum = 0, maximum = 100 },
                "estimate" => new { type = new[] { "integer", "null" }, minimum = 0 },
                "assignee" => new { type = new[] { "string", "null" }, format = "uuid" },
                "start" or "end" => new { type = new[] { "string", "null" }, format = "date-time" },
                "verifiedAt" => new { type = "string", format = "date-time" },
                "projectId" or "taskId" or "entryId" => new { type = "string", format = "uuid" },
                _ => new { type = "string" }
            };
        return new(name, description, new(properties, required));
    }

    public static readonly Tool[] All =
    [
        Define("list_projects", "Read current revision, project counts and members. Review any existing draft before editing.", ""),
        Define("list_tasks", "Read project tasks, derived status, progress history and predecessor IDs.", "projectId"),
        Define("add_project", "Create a project using a stable caller-supplied UUID.", "revision projectId name"),
        Define("add_task", "Create a task using a stable caller-supplied UUID.", "revision projectId taskId name"),
        Define("update_task", "Patch supplied fields only. Estimate in minutes. Predecessors replaces all incoming dependencies.",
            "revision projectId taskId", "name estimate assignee start end predecessors"),
        Define("record_progress", "Append a verified result with commit or test evidence, timestamp with offset and remaining work. Reuse entryId on retry.",
            "revision projectId taskId entryId percent verifiedAt evidence remaining")
    ];
}
