using SchedulerCore.Models.SaveData;
using SchedulerCore.Domain;

namespace SchedulerCore.Application;

public static class ProjectProgress
{
    public static Dictionary<string, string[]> Dependencies(TaskEditorDataModel editor)
    {
        var owner = editor.Nodes.SelectMany(n => n.Ports.Select(p => (p.Id, Node: n.Id)))
            .ToDictionary(pair => pair.Id, pair => pair.Node);
        var links = editor.Connections.ToLookup(c => owner[c.ToPortId], c => owner[c.FromPortId]);
        return editor.Nodes.ToDictionary(n => n.Id, n => links[n.Id].ToArray());
    }

    public static object Summary(RootSaveDataModel root, DateTime now, string revision, bool editing) =>
        new { revision, editing, members = root.Members.Select(m =>
                new { id = m.MemberId, name = m.PrimaryName, secondary = m.SecondaryName }),
                projects = root.Projects.Select(p => new { projectId = p.ProjectId, name = p.ProjectName,
                    total = p.TaskEditor.Nodes.Count, done = p.TaskEditor.Nodes.Count(n => n.Details.EndDateTime <= now) }) };

    public static object Describe(ProjectDataModel project, DateTime now)
    {
        var editor = project.TaskEditor;
        var links = Dependencies(editor);
        var nodes = editor.Nodes.ToDictionary(n => n.Id);
        var tasks = editor.Nodes.Select(node =>
        {
            var d = node.Details;
            var predecessors = links[node.Id];
            var state = TaskStateRules.Evaluate(d.StartDateTime, d.EndDateTime, now, () =>
                d.SuspensionPeriods.Any(p => p.StartDateTime <= now && now <= p.EndDateTime) ||
                predecessors.Any(id => !(nodes[id].Details.EndDateTime <= now)));
            return new { taskId = node.Id, name = d.TaskName, status = state.ToString(), predecessors,
                assignee = d.AssigneeMemberId, collaborators = d.CollaboratorMemberIds,
                start = d.StartDateTime, end = d.EndDateTime, estimate = d.WorkEstimateMinutes,
                progress = d.ProgressHistory?.MaxBy(p => p.VerifiedAt), history = d.ProgressHistory };
        }).ToList();
        return new { projectId = project.ProjectId, name = project.ProjectName, tasks,
            done = tasks.Count(t => t.status == "Done"), total = tasks.Count };
    }

    public static void Record(NodeDetailsDataModel task, ProgressEntry entry)
    {
        var history = task.ProgressHistory ??= [];
        if (history.SingleOrDefault(e => e.Id == entry.Id) is { } existing)
        {
            if (existing != entry) throw new InvalidOperationException("Progress ID already used");
            return;
        }
        history.Add(entry);
    }
}
