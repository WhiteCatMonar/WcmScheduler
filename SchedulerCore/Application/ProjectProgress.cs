using SchedulerCore.Models.SaveData;
using SchedulerCore.Domain;

namespace SchedulerCore.Application;

public sealed record MemberSummary(Guid Id, string? Name, string? Secondary);
public sealed record TaskVerification(string TaskId, string? TaskName, int Percent,
    DateTimeOffset VerifiedAt, string Remaining);
public sealed record ProjectSummary(Guid ProjectId, string? Name, int Total, int Done,
    int Ready, int InProgress, int Pending, int VerifiedTasks, TaskVerification? LatestVerification);
public sealed record WorkspaceSummary(MemberSummary[] Members, ProjectSummary[] Projects);
public sealed record TaskSummary(string TaskId, string? Name, string Status, string[] Predecessors,
    Guid? Assignee, Guid[] Collaborators, DateTime? Start, DateTime? End, int? Estimate,
    ProgressEntry? Progress, ProgressEntry[]? History,
    WorkEventEntry? WorkEvent = null, WorkEventEntry[]? WorkHistory = null);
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
                var verified = p.TaskEditor.Nodes
                    .Where(n => n.Details.ProgressHistory is { Count: > 0 })
                    .Select(n =>
                    {
                        var entry = Latest(n.Details)!;
                        return new TaskVerification(n.Id, n.Details.TaskName, entry.Percent,
                            entry.VerifiedAt, entry.Remaining);
                    }).ToList();
                return new ProjectSummary(p.ProjectId, p.ProjectName, counts.Total, counts.Done,
                    counts.Ready, counts.InProgress, counts.Pending, verified.Count,
                    verified.MaxBy(t => t.VerifiedAt));
            }).ToArray());

    private static ProgressEntry? Latest(NodeDetailsDataModel details) =>
        details.ProgressHistory?.MaxBy(entry => entry.VerifiedAt);

    public static ProjectDetails Describe(RootSaveDataModel root, Guid projectId, DateTime now)
    {
        var project = root.Projects.SingleOrDefault(p => p.ProjectId == projectId)
            ?? throw new ArgumentException("Unknown project");
        return Describe(project, now);
    }

    internal static ProjectDetails Describe(ProjectDataModel project, DateTime now)
    {
        var rows = Resolve(project.TaskEditor, now).ToList();
        var counts = TaskCounts.Count(rows.Select(t => t.State));
        var tasks = rows.Select(row =>
        {
            var d = row.Node.Details;
            return new TaskSummary(row.Node.Id, d.TaskName, row.State.ToString(),
                row.Prior.Select(p => p.Id).ToArray(), d.AssigneeMemberId, [.. d.CollaboratorMemberIds],
                d.StartDateTime, d.EndDateTime, d.WorkEstimateMinutes,
                Latest(d), d.ProgressHistory?.ToArray(), ProjectWorkEvents.Latest(d), d.WorkHistory?.ToArray());
        }).ToArray();
        return new(project.ProjectId, project.ProjectName, tasks, counts.Done, counts.Total);
    }

    public static IReadOnlyList<ProgressEntry> Record(RootSaveDataModel root, Guid projectId, Guid taskId, ProgressEntry entry)
    {
        var task = ProjectChanges.Task(ProjectChanges.Editor(root, projectId), taskId).Details;
        WorkspaceValidator.ValidateEntry(entry);
        if (task.ProgressHistory?.SingleOrDefault(e => e.Id == entry.Id) is { } existing)
        {
            // A pre-source MCP retry must preserve the archived record, including its unknown origin.
            var retry = existing.Source == null && entry.Source == ProgressEntry.Mcp
                ? entry with { Source = null } : entry;
            if (existing != retry) throw new InvalidOperationException("Progress ID already used");
            return task.ProgressHistory.ToArray();
        }
        WorkspaceValidator.ValidateIdentities(root, entry.Id);
        (task.ProgressHistory ??= []).Add(entry);
        return task.ProgressHistory.ToArray();
    }
}
