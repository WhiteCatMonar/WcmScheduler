using SchedulerCore.Application;
using SchedulerCore.Infrastructure;
using SchedulerCore.Models.SaveData;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

internal sealed class Workspace(string formal)
{
    public object Call(string name, JsonObject args)
    {
        var tool = Tools.All.Single(t => t.name == name);
        if (args.Any(p => !tool.inputSchema.properties.ContainsKey(p.Key)) ||
            tool.inputSchema.required.Any(k => args[k] == null))
            throw new ArgumentException("Check required arguments and property names");

        using var session = new WorkspaceSession(formal);
        var root = session.Data;
        var revision = session.Revision;
        ProjectDataModel Project() => root.Projects.Single(p => p.ProjectId == Id(args, "projectId"));

        if (name == "list_projects")
            return new { revision, editing = session.HasDraft, members = root.Members.Select(m =>
                new { id = m.MemberId, name = m.PrimaryName, secondary = m.SecondaryName }),
                projects = root.Projects.Select(p => new { projectId = p.ProjectId, name = p.ProjectName,
                    total = p.TaskEditor.Nodes.Count, done = p.TaskEditor.Nodes.Count(n => n.Details.EndDateTime <= DateTime.Now) }) };
        if (name == "list_tasks")
            return new { revision, project = ProjectProgress.Describe(Project(), DateTime.Now) };

        var expected = Text(args, "revision");
        if (name == "add_project")
            ProjectChanges.AddProject(root, Id(args, "projectId"), Text(args, "name"));
        else
            ChangeTask(Project().TaskEditor, name, args);
        var changed = session.Commit(expected);
        return new { revision = session.Revision, changed };
    }

    private static Guid Id(JsonObject args, string field) => Guid.ParseExact(Text(args, field), "D");

    private static string Text(JsonObject args, string field)
    {
        var text = args[field]!.GetValue<string>().Trim();
        return text.Length > 0 ? text : throw new ArgumentException("Empty " + field);
    }

    private static void ChangeTask(TaskEditorDataModel editor, string name, JsonObject args)
    {
        var id = Id(args, "taskId");
        var node = editor.Nodes.SingleOrDefault(n => Guid.Parse(n.Id) == id);
        if (name == "add_task")
        {
            ProjectChanges.AddTask(editor, id, Text(args, "name"));
            return;
        }
        if (node == null) throw new ArgumentException("Unknown task");
        var d = node.Details;
        if (name == "record_progress")
        {
            var timestamp = Text(args, "verifiedAt");
            if (!Regex.IsMatch(timestamp, @"(Z|[+-]\d\d:\d\d)$"))
                throw new ArgumentException("Use an ISO timestamp with UTC offset");
            ProjectProgress.Record(d, new(Id(args, "entryId"), args["percent"]!.GetValue<int>(),
                Text(args, "evidence"), args["verifiedAt"]!.Deserialize<DateTimeOffset>(),
                args["remaining"]!.GetValue<string>()));
            return;
        }

        ProjectChanges.UpdateTask(editor, node, new TaskUpdate(
            args.ContainsKey("name") ? Text(args, "name") : d.TaskName,
            args.ContainsKey("estimate") ? args["estimate"]?.GetValue<int>() : d.WorkEstimateMinutes,
            args.ContainsKey("assignee") ? args["assignee"]?.Deserialize<Guid>() : d.AssigneeMemberId,
            args.ContainsKey("start") ? args["start"]?.Deserialize<DateTime>().ToLocalTime() : d.StartDateTime,
            args.ContainsKey("end") ? args["end"]?.Deserialize<DateTime>().ToLocalTime() : d.EndDateTime,
            args.ContainsKey("predecessors") ? args["predecessors"]?.Deserialize<Guid[]>()
                ?? throw new ArgumentException("Expected a predecessor array") : null));
    }
}
