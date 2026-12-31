using SchedulerCore.Models.SaveData;
using SchedulerCore.Domain;

namespace SchedulerCore.Application;

public static class WorkspaceValidator
{
    public static void Validate(RootSaveDataModel root)
    {
        ValidateIdentities(root);
        var members = root.Members.Select(m => m.MemberId).ToHashSet();
        foreach (var project in root.Projects)
        {
            foreach (var info in project.MemberInfo)
                if (!members.Contains(info.MemberId) || info.ParticipationEndDate < info.ParticipationStartDate ||
                    info.WorkTimes.Any(w => w.WorkTimeMinutes < 0))
                    throw new InvalidDataException("Invalid member calendar");

            var editor = project.TaskEditor;
            foreach (var node in editor.Nodes)
            {
                if (node.Type != "TaskNode")
                    throw new InvalidDataException("Unsupported node type. Expected TaskNode.");
                var detail = node.Details;
                ValidateTask(detail.StartDateTime, detail.EndDateTime, detail.WorkEstimateMinutes,
                    detail.AssigneeMemberId, members);
                if (detail.SuspensionPeriods.Any(p => !TaskStateRules.ValidDates(p.StartDateTime, p.EndDateTime)))
                    throw new InvalidDataException("Suspension ends before it starts");
                if (detail.CollaboratorMemberIds.Any(id => !members.Contains(id)))
                    throw new InvalidDataException("Invalid task details");
                foreach (var entry in detail.ProgressHistory ?? [])
                {
                    ValidateEntry(entry);
                }
                foreach (var entry in detail.WorkHistory ?? [])
                    ValidateWorkEvent(entry);
            }
            Dependencies(editor.Nodes, editor.Connections);
        }
    }

    // Existing IDs and proposed additions must share a single workspace-wide namespace.
    internal static void ValidateIdentities(RootSaveDataModel root, params Guid[] additions)
    {
        var ids = new HashSet<Guid>();
        void Register(Guid id)
        {
            if (id == Guid.Empty || !ids.Add(id))
                throw new InvalidDataException("Missing or duplicate ID: " + id);
        }

        foreach (var member in root.Members)
            Register(member.MemberId);
        foreach (var project in root.Projects)
        {
            Register(project.ProjectId);
            foreach (var node in project.TaskEditor.Nodes)
            {
                Register(Guid.Parse(node.Id));
                foreach (var entry in node.Details.ProgressHistory ?? [])
                    Register(entry?.Id ?? throw new InvalidDataException("Missing progress entry"));
                foreach (var entry in node.Details.WorkHistory ?? [])
                    Register(entry?.Id ?? throw new InvalidDataException("Missing work event"));
                foreach (var port in node.Ports)
                    Register(Guid.Parse(port.Id));
            }
            foreach (var line in project.TaskEditor.Connections)
                Register(Guid.Parse(line.Id));
        }
        foreach (var id in additions)
            Register(id);
    }

    internal static void ValidateEntry(ProgressEntry entry)
    {
        if (entry.Source is not (null or ProgressEntry.Gui or ProgressEntry.Mcp) ||
            ProgressRules.Check(entry.Percent, entry.Evidence, entry.Remaining,
                entry.VerifiedAt, DateTimeOffset.UtcNow) != ProgressErrors.None)
            throw new InvalidDataException("Invalid progress evidence");
    }

    internal static void ValidateWorkEvent(WorkEventEntry entry)
    {
        if (entry.Source is not (WorkEventEntry.Gui or WorkEventEntry.Mcp) ||
            !WorkEventRules.Valid(entry.Actor, entry.State, entry.OccurredAt, entry.Evidence,
                entry.Remaining, entry.Reference, DateTimeOffset.UtcNow))
            throw new InvalidDataException("Invalid work event");
    }

    internal static void ValidateTask(DateTime? start, DateTime? end, int? estimate,
        Guid? assignee, IEnumerable<Guid> members)
    {
        if (!TaskStateRules.ValidDates(start, end) || estimate < 0 ||
            (assignee.HasValue && !members.Contains(assignee.Value)))
            throw new InvalidDataException("Invalid task details");
    }

    internal static Dictionary<NodeDataModel, List<NodeDataModel>> Dependencies(
        IReadOnlyList<NodeDataModel> nodes, IEnumerable<ConnectionDataModel> lines)
    {
        var ports = new Dictionary<string, (NodeDataModel Node, string Type)>();
        var predecessors = nodes.ToDictionary(n => n, _ => new List<NodeDataModel>());
        foreach (var node in nodes)
        {
            foreach (var port in node.Ports)
            {
                if (port.Type is not ("Input" or "Output"))
                    throw new InvalidDataException("Invalid port type");
                ports.Add(port.Id, (node, port.Type));
            }
        }
        foreach (var line in lines)
        {
            if (!ports.TryGetValue(line.FromPortId, out var from) || from.Type != "Output" ||
                !ports.TryGetValue(line.ToPortId, out var to) || to.Type != "Input")
                throw new InvalidDataException("Invalid dependency");
            predecessors[to.Node].Add(from.Node);
        }
        DependencyGraph.Order(nodes, node => predecessors[node]);
        return predecessors;
    }
}
