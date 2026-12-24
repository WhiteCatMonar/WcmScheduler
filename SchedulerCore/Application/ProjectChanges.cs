using SchedulerCore.Domain;
using SchedulerCore.Models.SaveData;

namespace SchedulerCore.Application;

public static class ProjectChanges
{
    public static void AddProject(RootSaveDataModel root, Guid id, string title)
    {
        var existing = root.Projects.SingleOrDefault(p => p.ProjectId == id);
        if (existing == null)
        {
            WorkspaceValidator.ValidateIdentities(root, id);
            root.Projects.Add(new() { ProjectId = id, ProjectName = title });
        }
        else if (existing.ProjectName != title)
            throw new InvalidOperationException("Project ID already used");
    }

    public static void AddTask(RootSaveDataModel root, Guid projectId, Guid id, string title)
    {
        var editor = Editor(root, projectId);
        var node = editor.Nodes.SingleOrDefault(n => Guid.Parse(n.Id) == id);
        if (node != null)
        {
            if (node.Details.TaskName != title) throw new InvalidOperationException("Task ID already used");
            return;
        }
        var candidate = CreateTask(id, title, editor.Nodes.Count);
        WorkspaceValidator.ValidateIdentities(root, [id, .. candidate.Ports.Select(p => Guid.Parse(p.Id))]);
        editor.Nodes.Add(candidate);
    }

    public static NodeDataModel CreateTask(Guid id, string title, int index)
    {
        return new NodeDataModel
        {
            Id = id.ToString(), Details = new() { TaskName = title },
            Position = new() { X = 20 + index % 4 * 300, Y = 20 + index / 4 * 180 },
            Ports = [new() { Name = "Input", Type = "Input" }, new() { Name = "Output", Type = "Output" }]
        };
    }

    internal static TaskEditorDataModel Editor(RootSaveDataModel root, Guid projectId) =>
        root.Projects.SingleOrDefault(p => p.ProjectId == projectId)?.TaskEditor
        ?? throw new ArgumentException("Unknown project");

    internal static NodeDataModel Task(TaskEditorDataModel editor, Guid id) =>
        editor.Nodes.SingleOrDefault(n => Guid.Parse(n.Id) == id)
        ?? throw new ArgumentException("Unknown task");

    public static void UpdateTask(RootSaveDataModel root, Guid projectId, Guid taskId, TaskUpdate update)
    {
        var editor = Editor(root, projectId);
        var node = Task(editor, taskId);
        var details = node.Details;
        var start = update.Start.Or(details.StartDateTime);
        var end = update.End.Or(details.EndDateTime);
        var estimate = update.Estimate.Or(details.WorkEstimateMinutes);
        var assignee = update.Assignee.Or(details.AssigneeMemberId);
        WorkspaceValidator.ValidateTask(start, end, estimate, assignee, root.Members.Select(m => m.MemberId));

        // Build and validate the entire candidate before mutating any object owned by the caller.
        var lines = update.Predecessors == null ? editor.Connections
            : PlanConnections(editor, node, update.Predecessors);

        details.TaskName = update.Name ?? details.TaskName;
        details.WorkEstimateMinutes = estimate;
        details.AssigneeMemberId = assignee;
        details.StartDateTime = start;
        details.EndDateTime = end;
        editor.Connections = lines;
    }

    private static List<ConnectionDataModel> PlanConnections(TaskEditorDataModel editor, NodeDataModel node,
        IReadOnlyList<Guid> required)
    {
        if (required.Distinct().Count() != required.Count)
            throw new ArgumentException("Duplicate dependency");

        var wanted = required.Select(id => Task(editor, id)).ToHashSet();
        var owners = editor.Nodes.SelectMany(n => n.Ports.Select(p => (p.Id, Node: n)))
            .ToDictionary(p => p.Id, p => p.Node);
        var result = new List<ConnectionDataModel>();
        foreach (var line in editor.Connections)
        {
            if (owners[line.ToPortId] != node || wanted.Remove(owners[line.FromPortId]))
                result.Add(line);
        }
        foreach (var source in wanted)
        {
            var output = source.Ports.FirstOrDefault(p => p.Type == "Output");
            var input = node.Ports.FirstOrDefault(p => p.Type == "Input");
            if (output == null || input == null) throw new ArgumentException("Missing dependency port");
            result.Add(new() { FromPortId = output.Id, ToPortId = input.Id });
        }
        WorkspaceValidator.Dependencies(editor.Nodes, result);
        return result;
    }
}

// Default means omitted. Supplying null explicitly clears an optional field.
public readonly record struct Change<T>
{
    private readonly bool supplied;
    private readonly T value;

    public Change(T value) => (supplied, this.value) = (true, value);
    public T Or(T current) => supplied ? value : current;
}

public sealed record TaskUpdate(string? Name = null, Change<int?> Estimate = default,
    Change<Guid?> Assignee = default, Change<DateTime?> Start = default,
    Change<DateTime?> End = default, IReadOnlyList<Guid>? Predecessors = null);
