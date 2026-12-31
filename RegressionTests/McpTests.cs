using SchedulerCore.Infrastructure;
using MainApplication.ViewModels;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

internal static partial class Program
{
    static void McpTests(string path, SchedulerViewModel gui, string exe)
    {
        using var child = Process.Start(new ProcessStartInfo(exe)
        {
            ArgumentList = { path }, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8,
            UseShellExecute = false, CreateNoWindow = true
        })!;
        var seq = 0;
        JsonNode Request(string method, object parameters)
        {
            child.StandardInput.WriteLine(JsonSerializer.Serialize(new { jsonrpc = "2.0", id = ++seq, method, @params = parameters }));
            var reply = JsonNode.Parse(child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)).Result!)!;
            if ((int)reply["id"]! != seq || reply["error"] != null) throw new Exception(reply.ToString());
            return reply["result"]!;
        }
        JsonNode Call(string name, object arguments, bool fail = false)
        {
            var result = Request("tools/call", new { name, arguments });
            if ((bool)result["isError"]! != fail) throw new Exception(result.ToString());
            var text = result["content"]![0]!["text"]!.GetValue<string>();
            return fail ? JsonValue.Create(text)! : JsonNode.Parse(text)!;
        }

        void ExpectError(string line, int code, string label)
        {
            child.StandardInput.WriteLine(line);
            var reply = JsonNode.Parse(child.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(8)).Result!)!;
            Check((int)reply["error"]!["code"]! == code, label);
        }

        ExpectError("{", -32700, "MCP invalid JSON");
        ExpectError("[]", -32600, "MCP invalid envelope");
        ExpectError("""{"jsonrpc":"2.0","id":null,"method":"ping"}""", -32600, "MCP rejects null request ID");
        ExpectError("""{"jsonrpc":"2.0","id":"early","method":"tools/list"}""", -32002, "MCP before initialize");
        ExpectError("""{"jsonrpc":"2.0","id":"bad","method":"initialize","params":{}}""", -32602, "MCP missing clientInfo");
        Check(Request("initialize", new { protocolVersion = "2025-06-18", capabilities = new { },
            clientInfo = new { name = "Fixture", version = "1" } })["capabilities"]!["tools"] != null, "MCP initialize");
        ExpectError("""{"jsonrpc":"2.0","id":"wait","method":"tools/list"}""", -32002, "MCP requires initialized notification");
        child.StandardInput.WriteLine("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");
        child.StandardInput.WriteLine("""{"jsonrpc":"2.0","method":"notifications/unknown"}""");
        Check(Request("ping", new { }).AsObject().Count == 0, "MCP unknown notification has no response");
        ExpectError("""{"jsonrpc":"2.0","id":"again","method":"initialize"}""", -32600, "MCP rejects second handshake");
        ExpectError("""{"jsonrpc":"2.0","id":"unknown","method":"badMethod"}""", -32601, "MCP unknown method");
        ExpectError("""{"jsonrpc":"2.0","id":"args","method":"tools/call","params":{"name":"list_tasks","arguments":[]}}""",
            -32602, "MCP arguments must be an object");
        var tools = Request("tools/list", new { })["tools"]!.AsArray();
        Check(tools.Select(tool => tool!["name"]!.ToString()).Order().SequenceEqual(
            new[] { "add_project", "add_task", "list_projects", "list_tasks", "record_progress", "record_work_event", "search_tasks", "update_task" }),
            "MCP discovery");
        var search = tools.Single(tool => tool!["name"]!.ToString() == "search_tasks")!;
        Check((bool)search["annotations"]!["readOnlyHint"]! &&
            (int)search["inputSchema"]!["properties"]!["pageSize"]!["maximum"]! == 100, "search schema and read-only hint");
        var original = File.ReadAllText(path);
        var edit = gui.GetEditFilePathFor(path);
        string Rev() => Call("list_projects", new { })["revision"]!.ToString();
        var initial = Rev();
        var projectId = Guid.NewGuid();
        var taskId = Guid.NewGuid();
        var next = Guid.NewGuid();
        var create = new { projectId, name = "架空の天文台", revision = initial };
        using (ProjectStore.Lock(path))
            Check(Call("add_project", create, true).ToString().Contains("busy"), "MCP lock contention");
        Call("add_project", create);
        Check(Call("add_project", create, true).ToString().Contains("Stale"), "MCP stale revision");
        Check(Call("list_projects", new { })["projects"]!.AsArray().Count == 2, "MCP multiple projects");
        Call("add_task", new { projectId, taskId, name = "調整", revision = Rev() });
        Call("add_task", new { projectId, taskId = next, name = "観測", revision = Rev() });
        Call("update_task", new { projectId, taskId = next, predecessors = new[] { taskId }, estimate = 75, revision = Rev() });
        var before = File.ReadAllText(edit);
        Call("update_task", new { projectId, taskId, predecessors = new[] { next }, revision = Rev() }, true);
        Call("update_task", new { projectId, taskId, predecessors = new[] { Guid.NewGuid() }, revision = Rev() }, true);
        Check(before == File.ReadAllText(edit), "MCP rejects invalid dependencies without writes");
        var entryId = Guid.NewGuid();
        object Progress() => new { revision = Rev(), projectId, taskId, entryId, percent = 60,
            evidence = "Fixture suite: 3 passed", verifiedAt = "2024-02-04T00:00:00Z", remaining = "再測定" };
        Call("record_progress", Progress());
        Check(!(bool)Call("record_progress", Progress())["changed"]!, "MCP idempotent evidence");
        var afterProgress = File.ReadAllText(edit);
        Call("update_task", new { revision = Rev(), projectId, taskId, estimate = "90" }, true);
        Call("update_task", new { revision = Rev(), projectId, taskId, estimate = -1 }, true);
        Call("update_task", new { revision = Rev(), projectId, taskId, start = "2025-01-01" }, true);
        Call("update_task", new { revision = Rev(), projectId, taskId, extra = 3 }, true);
        Call("record_progress", new { revision = Rev(), projectId, taskId, entryId, percent = 40 }, true);
        Check(afterProgress == File.ReadAllText(edit), "MCP invalid tool inputs leave files unchanged");
        Call("record_progress", new { revision = Rev(), projectId, taskId, entryId, percent = 90,
            evidence = "alternate evidence", verifiedAt = "2024-02-04T00:00:00Z", remaining = "確認" }, true);
        Call("record_progress", new { revision = Rev(), projectId, taskId, entryId = Guid.NewGuid(), percent = 50,
            evidence = "  ", verifiedAt = "2024-02-04T00:00:00Z", remaining = "確認" }, true);
        Check(File.ReadAllText(edit) == afterProgress, "MCP rejects reused evidence IDs and empty evidence");
        Call("update_task", new { revision = Rev(), projectId, taskId, assignee = Guid.NewGuid() }, true);
        Check(File.ReadAllText(edit) == afterProgress, "MCP rejects unknown assignee");
        var tasks = Call("list_tasks", new { projectId })["project"]!["tasks"]!;
        Check(tasks[1]!["status"]!.ToString() == "Pending" && tasks[0]!["history"]!.AsArray().Count == 1 &&
              original == File.ReadAllText(path), "MCP status, evidence, draft only");
        Check(gui.CheckExternalChanges() && gui.TeamProjects.Projects.Count == 2 &&
            gui.TeamProjects.Projects[1].DependencyEditor.Nodes.Nodes[0].Detail.ProgressNewestFirst.Single().Percent == 60,
            "GUI imports MCP evidence");
        Check(gui.Save() && ProjectStore.Read(File.ReadAllText(path)).Projects[1].TaskEditor.Nodes[0]
            .Details.ProgressHistory!.Single().Remaining == "再測定", "GUI persists evidence");
        OverviewTests(gui, edit, () => Call("list_projects", new { }), key => Call("list_tasks", new { projectId = key }));
        PresentationTests(path);
        NavigationTests(System.IO.Path.GetDirectoryName(path)!);
        PreviewTests(System.IO.Path.GetDirectoryName(path)!);
        EntryTests(path, Call);
        ProgressImportTests(path, Call);
        EntryTransitionTests(System.IO.Path.GetDirectoryName(path)!);
        TaskSearchTests(path, Call);
        SaveValidationTests(path, Call);
        WorkEventTests(path, Call);
        File.WriteAllText(edit, "{}");
        Call("list_projects", new { }, true);
        Check(File.ReadAllText(edit) == "{}", "MCP rejects corrupt draft");
        child.StandardInput.Close();
        Check(child.WaitForExit(3000) && child.ExitCode == 0, "MCP EOF");
    }
}
