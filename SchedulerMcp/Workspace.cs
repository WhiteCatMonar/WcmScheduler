using SchedulerCore.Models.SaveData;
using SchedulerCore.Domain;
using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using System.Text.Json;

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

        if (tool.name == "search_tasks")
        {
            T? Filter<T>(string key) where T : struct, Enum
            {
                if (!fields.TryGetValue(key, out var value)) return null;
                var name = value.GetString();
                return name != null && Enum.GetNames<T>().Contains(name) ? Enum.Parse<T>(name)
                    : throw new ArgumentException("Unknown " + key);
            }

            int page = fields.TryGetValue("page", out var number) ? number.GetInt32() : 1;
            int pageSize = fields.TryGetValue("pageSize", out var size) ? size.GetInt32() : Tools.DefaultPageSize;
            if (page < 1 || pageSize is < 1 or > Tools.MaxPageSize)
                throw new ArgumentException($"Expected page >= 1 and pageSize 1..{Tools.MaxPageSize}");
            if (page > 1 && (!fields.ContainsKey("revision") || !fields.ContainsKey("asOf")))
                throw new ArgumentException("Reuse revision and asOf from page 1");
            if (fields.ContainsKey("revision") && Text("revision") != revision)
                throw new InvalidOperationException("Stale revision. Restart the search.");

            var asOf = fields.TryGetValue("asOf", out var instant) ? OffsetTimestamp.Parse(instant) : DateTimeOffset.Now;
            var query = new TaskQuery(fields.ContainsKey("projectId") ? Id("projectId") : null,
                fields.ContainsKey("query") ? Text("query") : null,
                Filter<VerificationFilter>("verification"), Filter<TaskState>("status"));
            var matches = new TaskSearch(root, asOf.LocalDateTime).Find(query);
            var offset = (long)(page - 1) * pageSize;
            var tasks = matches.Skip((int)Math.Min(offset, matches.Count)).Take(pageSize)
                .Select(m => new { m.ProjectId, m.ProjectName, m.Item.TaskId, m.Item.Name,
                    m.Item.Status, m.Item.Assignee, m.Item.Progress, m.Item.WorkEvent }).ToArray();
            int? nextPage = offset + pageSize < matches.Count ? page + 1 : null;
            return new { revision, asOf, page, pageSize, total = matches.Count, nextPage, tasks };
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
                    fields["percent"].GetInt32(), Text("evidence"), OffsetTimestamp.Parse(fields["verifiedAt"]),
                    fields["remaining"].GetString() ?? throw new ArgumentException("Expected remaining text"),
                    ProgressEntry.Mcp));
                break;
            case "record_work_event":
                ProjectWorkEvents.Record(root, projectId, Id("taskId"), new(Id("entryId"),
                    Text("actor"), Text("state"), OffsetTimestamp.Parse(fields["occurredAt"]),
                    Text("evidence"), fields["remaining"].GetString() ?? throw new ArgumentException("Expected remaining text"),
                    fields.TryGetValue("reference", out var reference) && reference.ValueKind != JsonValueKind.Null
                        ? Text("reference") : null, WorkEventEntry.Mcp));
                break;
            case "update_task":
                var update = new TaskUpdate(
                    fields.ContainsKey("name") ? Text("name") : null,
                    Optional("estimate", value => value.GetInt32()),
                    Optional("assignee", value => value.GetGuid()),
                    Optional("start", value => OffsetTimestamp.Parse(value).LocalDateTime),
                    Optional("end", value => OffsetTimestamp.Parse(value).LocalDateTime),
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
}
