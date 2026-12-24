using SchedulerCore.Models.SaveData;

namespace SchedulerCore.Application;

public static class ProjectChanges
{
    public static void AddProject(RootSaveDataModel root, Guid id, string title)
    {
        var existing = root.Projects.SingleOrDefault(p => p.ProjectId == id);
        if (existing == null)
            root.Projects.Add(new() { ProjectId = id, ProjectName = title });
        else if (existing.ProjectName != title)
            throw new InvalidOperationException("Project ID already used");
    }

    public static void AddTask(TaskEditorDataModel editor, Guid id, string title)
    {
        var node = editor.Nodes.SingleOrDefault(n => Guid.Parse(n.Id) == id);
        if (node != null)
        {
            if (node.Details.TaskName != title) throw new InvalidOperationException("Task ID already used");
            return;
        }
        editor.Nodes.Add(CreateTask(id, title, editor.Nodes.Count));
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

    public static void UpdateTask(TaskEditorDataModel editor, NodeDataModel node, TaskUpdate update)
    {
        var details = node.Details;
        details.TaskName = update.Name;
        details.WorkEstimateMinutes = update.Estimate;
        details.AssigneeMemberId = update.Assignee;
        details.StartDateTime = update.Start;
        details.EndDateTime = update.End;
        if (update.Predecessors != null)
            ReplacePredecessors(editor, node, update.Predecessors);
    }

    private static void ReplacePredecessors(TaskEditorDataModel editor, NodeDataModel node, Guid[] required)
    {
        if (required.Distinct().Count() != required.Length)
            throw new ArgumentException("Duplicate dependency");
        var outputs = required.Select(key => editor.Nodes.Single(n => Guid.Parse(n.Id) == key)
            .Ports.First(p => p.Type == "Output").Id).ToHashSet();
        var inputs = node.Ports.Where(p => p.Type == "Input").Select(p => p.Id).ToList();
        editor.Connections.RemoveAll(c => inputs.Contains(c.ToPortId) && !outputs.Contains(c.FromPortId));
        foreach (var output in outputs)
            if (!editor.Connections.Any(c => inputs.Contains(c.ToPortId) && c.FromPortId == output))
                editor.Connections.Add(new() { FromPortId = output, ToPortId = inputs.First() });
    }
}

public sealed record TaskUpdate(string? Name, int? Estimate, Guid? Assignee,
    DateTime? Start, DateTime? End, Guid[]? Predecessors);
