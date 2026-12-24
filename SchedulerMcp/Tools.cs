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
