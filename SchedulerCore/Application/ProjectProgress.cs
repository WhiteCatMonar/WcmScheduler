using SchedulerCore.Models.SaveData;
using SchedulerCore.Domain;

namespace SchedulerCore.Application;

public sealed record MemberSummary(Guid Id, string? Name, string? Secondary);
public sealed record ProjectSummary(Guid ProjectId, string? Name, int Total, int Done);
public sealed record WorkspaceSummary(MemberSummary[] Members, ProjectSummary[] Projects);
public sealed record TaskSummary(string TaskId, string? Name, string Status, string[] Predecessors,
    Guid? Assignee, Guid[] Collaborators, DateTime? Start, DateTime? End, int? Estimate,
    ProgressEntry? Progress, ProgressEntry[]? History);
public sealed record ProjectDetails(Guid ProjectId, string? Name, TaskSummary[] Tasks, int Done, int Total);

public static class ProjectProgress
{
    private static IEnumerable<(NodeDataModel Node, TaskState State, List<NodeDataModel> Prior)>
        Resolve(TaskEditorDataModel editor, DateTime now)
    {
        var links = WorkspaceValidator.Dependencies(editor.Nodes, editor.Connections);
        foreach (var node in editor.Nodes)
        {
            var d = node.Details;
            var prior = links[node];
            var state = TaskStateRules.Evaluate(d.StartDateTime, d.EndDateTime, now,
                d.SuspensionPeriods.Select(p => (p.StartDateTime, p.EndDateTime)),
                prior.Select(p => p.Details.EndDateTime));
            yield return (node, state, prior);
        }
    }

    public static WorkspaceSummary Summary(RootSaveDataModel root, DateTime now) =>
        new(root.Members.Select(m => new MemberSummary(m.MemberId, m.PrimaryName, m.SecondaryName)).ToArray(),
            root.Projects.Select(p =>
            {
                var counts = TaskCounts.Count(Resolve(p.TaskEditor, now).Select(t => t.State));
                return new ProjectSummary(p.ProjectId, p.ProjectName, counts.Total, counts.Done);
            }).ToArray());

    public static ProjectDetails Describe(RootSaveDataModel root, Guid projectId, DateTime now)
    {
        var project = root.Projects.SingleOrDefault(p => p.ProjectId == projectId)
            ?? throw new ArgumentException("Unknown project");
        var rows = Resolve(project.TaskEditor, now).ToList();
        var counts = TaskCounts.Count(rows.Select(t => t.State));
        var tasks = rows.Select(row =>
        {
            var d = row.Node.Details;
            return new TaskSummary(row.Node.Id, d.TaskName, row.State.ToString(),
                row.Prior.Select(p => p.Id).ToArray(), d.AssigneeMemberId, [.. d.CollaboratorMemberIds],
                d.StartDateTime, d.EndDateTime, d.WorkEstimateMinutes,
                d.ProgressHistory?.MaxBy(p => p.VerifiedAt), d.ProgressHistory?.ToArray());
        }).ToArray();
        return new(projectId, project.ProjectName, tasks, counts.Done, counts.Total);
    }

    public static void Record(RootSaveDataModel root, Guid projectId, Guid taskId, ProgressEntry entry)
    {
        var task = ProjectChanges.Task(ProjectChanges.Editor(root, projectId), taskId).Details;
        WorkspaceValidator.ValidateEntry(entry);
        var history = task.ProgressHistory ??= [];
        if (history.SingleOrDefault(e => e.Id == entry.Id) is { } existing)
        {
            if (existing != entry) throw new InvalidOperationException("Progress ID already used");
            return;
        }
        history.Add(entry);
    }
}
