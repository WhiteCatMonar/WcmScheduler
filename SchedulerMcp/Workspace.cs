using SchedulerCore.Models.SaveData;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using System.Text.Json;
using System.Text.RegularExpressions;

internal sealed class Workspace(string formal)
{
    public object Call(Tools.Tool tool, JsonElement args)
    {
        var fields = args.EnumerateObject().ToDictionary(p => p.Name, p => p.Value);
        if (fields.Keys.Any(k => !tool.inputSchema.properties.ContainsKey(k)) ||
            tool.inputSchema.required.Any(k => !fields.ContainsKey(k)))
            throw new ArgumentException("Check required arguments and property names");

        string Text(string key)
        {
            var text = fields[key].GetString()?.Trim();
            return string.IsNullOrEmpty(text) ? throw new ArgumentException("Expected nonempty " + key) : text;
        }

        Guid Id(string key) => Guid.ParseExact(Text(key), "D");
        Change<T?> Optional<T>(string key, Func<JsonElement, T> parse) where T : struct =>
            fields.TryGetValue(key, out var value)
                ? new Change<T?>(value.ValueKind == JsonValueKind.Null ? null : parse(value))
                : default;

        using var session = new WorkspaceSession(formal);
        var revision = session.Revision;
        var root = session.Data;
        if (tool.name == "list_projects")
        {
            var summary = ProjectProgress.Summary(root, DateTime.Now);
            return new { revision, editing = session.HasDraft, summary.Members, summary.Projects };
        }

        var projectId = Id("projectId");
        if (tool.name == "list_tasks")
            return new { revision, project = ProjectProgress.Describe(root, projectId, DateTime.Now) };

        var expected = Text("revision");
        switch (tool.name)
        {
            case "add_project":
                ProjectChanges.AddProject(root, projectId, Text("name"));
                break;
            case "add_task":
                ProjectChanges.AddTask(root, projectId, Id("taskId"), Text("name"));
                break;
            case "record_progress":
                ProjectProgress.Record(root, projectId, Id("taskId"), new(Id("entryId"),
                    fields["percent"].GetInt32(), Text("evidence"), Timestamp(fields["verifiedAt"]),
                    fields["remaining"].GetString() ?? throw new ArgumentException("Expected remaining text"),
                    ProgressEntry.Mcp));
                break;
            case "update_task":
                var update = new TaskUpdate(
                    fields.ContainsKey("name") ? Text("name") : null,
                    Optional("estimate", value => value.GetInt32()),
                    Optional("assignee", value => value.GetGuid()),
                    Optional("start", value => Timestamp(value).LocalDateTime),
                    Optional("end", value => Timestamp(value).LocalDateTime),
                    fields.TryGetValue("predecessors", out var prior)
                        ? prior.EnumerateArray().Select(item => item.GetGuid()).ToArray() : null);
                ProjectChanges.UpdateTask(root, projectId, Id("taskId"), update);
                break;
            default:
                throw new ArgumentException("Unknown tool");
        }

        var changed = session.Commit(expected);
        return new { revision = session.Revision, changed };
    }

    private static DateTimeOffset Timestamp(JsonElement value)
    {
        if (value.GetString() is not { } text || !Regex.IsMatch(text, @"T\d\d:\d\d:\d\d(\.\d+)?(Z|[+-]\d\d:\d\d)$"))
            throw new ArgumentException("Use ISO date-time with UTC offset");
        return value.GetDateTimeOffset();
    }
}
