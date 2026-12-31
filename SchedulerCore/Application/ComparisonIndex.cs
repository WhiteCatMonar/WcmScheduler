using SchedulerCore.Models.SaveData;
using System.Text.Json;

namespace SchedulerCore.Application;

// The workspace validator guarantees global IDs. Keep parent IDs in the
// whole value so that moving the same evidence to another task is visible.
internal sealed class ComparedEntity(string type, Guid parent, string target, JsonElement value)
{
    public string Type => type;
    public Guid Parent => parent;
    public string Target => target;
    public JsonElement Whole => Type == "nodes"
        ? JsonSerializer.SerializeToElement(new { type, parent, value, predecessors = Fields["predecessors"], successors = Successors })
        : JsonSerializer.SerializeToElement(new { type, parent, value });
    public Guid[] Successors { get; init; } = [];
    public Dictionary<string, JsonElement> Fields { get; } = [];
    public Dictionary<string, Guid[]> Order { get; } = [];

    // Preserve all other persisted fields, even those without a dedicated UI label.
    public void Include(JsonElement element, params string[] except)
    {
        foreach (var property in element.EnumerateObject())
            if (!except.Contains(property.Name))
                Fields.Add(property.Name, property.Value);
    }
}

internal static class ComparisonIndex
{
    public static Dictionary<Guid, ComparedEntity> Build(RootSaveDataModel root)
    {
        var index = new Dictionary<Guid, ComparedEntity>();
        var data = JsonSerializer.SerializeToElement(root);
        var workspace = new ComparedEntity("workspace", Guid.Empty, "全体", data);
        index.Add(Guid.Empty, workspace);
        workspace.Include(data, "projects", "members");
        workspace.Order["projects"] = root.Projects.Select(p => p.ProjectId).ToArray();
        workspace.Order["members"] = root.Members.Select(m => m.MemberId).ToArray();
        foreach (var member in data.GetProperty("members").EnumerateArray())
        {
            var id = member.GetProperty("member-id").GetGuid();
            var person = new ComparedEntity("members", Guid.Empty, member.GetProperty("primary-name").ToString(), member);
            person.Include(member, "member-id");
            index.Add(id, person);
        }

        var projects = root.Projects.ToDictionary(p => p.ProjectId);
        foreach (var project in data.GetProperty("projects").EnumerateArray())
        {
            var id = project.GetProperty("project-id").GetGuid();
            AddProject(index, projects[id], project);
        }
        return index;
    }

    private static void AddProject(Dictionary<Guid, ComparedEntity> index, ProjectDataModel model, JsonElement project)
    {
        var id = model.ProjectId;
        var title = model.ProjectName ?? "無題";
        var group = new ComparedEntity("projects", Guid.Empty, title, project);
        index.Add(id, group);
        group.Include(project, "project-id", "task-editor");
        var editor = project.GetProperty("task-editor");
        group.Include(editor, "nodes", "connections");
        group.Order["nodes"] = model.TaskEditor.Nodes.Select(n => Guid.Parse(n.Id)).ToArray();
        group.Order["connections"] = model.TaskEditor.Connections.Select(n => Guid.Parse(n.Id)).ToArray();
        foreach (var line in editor.GetProperty("connections").EnumerateArray())
        {
            var link = new ComparedEntity("connections", id, title, line);
            link.Include(line, "id");
            index.Add(Guid.Parse(line.GetProperty("id").GetString()!), link);
        }

        AddTasks(index, model, editor);
    }

    private static void AddTasks(Dictionary<Guid, ComparedEntity> index, ProjectDataModel model, JsonElement editor)
    {
        var predecessors = WorkspaceValidator.Dependencies(model.TaskEditor.Nodes, model.TaskEditor.Connections)
            .ToDictionary(pair => Guid.Parse(pair.Key.Id), pair => pair.Value.Select(n => Guid.Parse(n.Id)).Order().ToArray());
        // Links live outside nodes. A deleted task still conflicts with a new
        // incoming or outgoing edge on the other side.
        var successors = predecessors.SelectMany(pair => pair.Value.Select(from => (from, to: pair.Key)))
            .ToLookup(edge => edge.from, edge => edge.to);
        foreach (var node in editor.GetProperty("nodes").EnumerateArray())
        {
            var taskId = Guid.Parse(node.GetProperty("id").GetString()!);
            var detail = node.GetProperty("details");
            var path = (model.ProjectName ?? "無題") + " / " + detail.GetProperty("task-name") + " [" + taskId.ToString("N")[..8] + "]";
            var task = new ComparedEntity("nodes", model.ProjectId, path, node)
            {
                Successors = successors[taskId].Order().ToArray()
            };
            index.Add(taskId, task);
            task.Include(node, "id", "details");
            task.Include(detail, "progress-history", "work-history");
            task.Fields["predecessors"] = JsonSerializer.SerializeToElement(predecessors[taskId]);
            foreach (var kind in new[] { "progress-history", "work-history" })
            {
                var entries = detail.TryGetProperty(kind, out var history) &&
                    history.ValueKind == JsonValueKind.Array ? history.EnumerateArray().ToArray() : [];
                task.Order[kind] = entries.Select(entry => entry.GetProperty("id").GetGuid()).ToArray();
                foreach (var entry in entries)
                    index.Add(entry.GetProperty("id").GetGuid(), new(kind, taskId, path, entry));
            }
        }
    }
}
