using SchedulerCore.Application;
using SchedulerCore.Domain;
using System.Text.Json.Serialization;

internal static class Tools
{
    internal const int DefaultPageSize = 50;
    internal const int MaxPageSize = 100;

    internal record Schema(Dictionary<string, object> properties, string[] required,
        string type = "object", bool additionalProperties = false);
    internal record Tool(string name, string description, Schema inputSchema,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] object? annotations = null);

    private static Tool Define(string name, string description, string fields, string optional = "")
    {
        var required = fields.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var properties = new Dictionary<string, object>();
        foreach (var key in required.Concat(optional.Split(' ', StringSplitOptions.RemoveEmptyEntries)))
            properties[key] = key switch
            {
                "query" => new { type = "string", minLength = 1, description = "Substring of project/task name or ID, latest verification evidence, work event actor/state/evidence/reference, or remaining work." },
                "verification" => new { type = "string", @enum = Enum.GetNames<VerificationFilter>(), description = "Partial includes recorded 0%. Verified means 100%." },
                "status" => new { type = "string", @enum = Enum.GetNames<TaskState>(), description = "Schedule state, independent of verification." },
                "page" => new { type = "integer", minimum = 1, maximum = int.MaxValue, @default = 1 },
                "pageSize" => new { type = "integer", minimum = 1, maximum = MaxPageSize, @default = DefaultPageSize },
                "asOf" => new { type = "string", format = "date-time", description = "Schedule evaluation instant with offset. Reuse the first page value." },
                "predecessors" => new { type = "array", items = new { type = "string", format = "uuid" }, uniqueItems = true },
                "percent" => new { type = "integer", minimum = 0, maximum = 100 },
                "estimate" => new { type = new[] { "integer", "null" }, minimum = 0 },
                "assignee" => new { type = new[] { "string", "null" }, format = "uuid" },
                "start" or "end" => new { type = new[] { "string", "null" }, format = "date-time" },
                "verifiedAt" or "occurredAt" => new { type = "string", format = "date-time" },
                "state" => new { type = "string", @enum = Enum.GetNames<WorkEventState>(), description = "Observed state; does not change schedule or verification." },
                "reference" => new { type = new[] { "string", "null" }, description = "Optional inert reference to thread, branch or artifact." },
                "projectId" or "taskId" or "entryId" => new { type = "string", format = "uuid" },
                _ => new { type = "string" }
            };
        return new(name, description, new(properties, required));
    }

    public static readonly Tool[] All =
    [
        Define("list_projects", "Read current revision, project counts and members. Review any existing draft before editing.", ""),
        Define("list_tasks", "Read project tasks, derived status, progress and observed work histories, predecessor IDs.", "projectId"),
        Define("search_tasks", "Read matching tasks in saved order. Omit filters for all projects and states. For subsequent pages keep filters and pageSize, pass revision and asOf from page 1.",
            "", "projectId query verification status page pageSize revision asOf") with { annotations = new { readOnlyHint = true } },
        Define("add_project", "Create a project using a stable caller-supplied UUID.", "revision projectId name"),
        Define("add_task", "Create a task using a stable caller-supplied UUID.", "revision projectId taskId name"),
        Define("update_task", "Patch supplied fields only. Estimate in minutes. Predecessors replaces all incoming dependencies.",
            "revision projectId taskId", "name estimate assignee start end predecessors"),
        Define("record_progress", "Append a verified result with commit or test evidence, timestamp with offset and remaining work. Reuse entryId on retry.",
            "revision projectId taskId entryId percent verifiedAt evidence remaining"),
        Define("record_work_event", "Append an observed work event with actor label, evidence, timestamp and remaining work. No percent or schedule changes. Reuse entryId on retry.",
            "revision projectId taskId entryId actor state occurredAt evidence remaining", "reference")
    ];
}
