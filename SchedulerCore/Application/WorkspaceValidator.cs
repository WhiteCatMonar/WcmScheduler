using SchedulerCore.Models.SaveData;
using SchedulerCore.Domain;

namespace SchedulerCore.Application;

public static class WorkspaceValidator
{
    public static void Validate(RootSaveDataModel root)
    {
        var ids = new HashSet<Guid>();
        void Register(Guid id)
        {
            if (id == Guid.Empty || !ids.Add(id))
                throw new InvalidDataException("Missing or duplicate ID: " + id);
        }
        var members = root.Members.Select(m => m.MemberId).ToHashSet();
        foreach (var member in root.Members)
            Register(member.MemberId);
        foreach (var project in root.Projects)
        {
            Register(project.ProjectId);
            foreach (var info in project.MemberInfo)
                if (!members.Contains(info.MemberId) || info.ParticipationEndDate < info.ParticipationStartDate ||
                    info.WorkTimes.Any(w => w.WorkTimeMinutes < 0))
                    throw new InvalidDataException("Invalid member calendar");

            var editor = project.TaskEditor;
            foreach (var node in editor.Nodes)
            {
                Register(Guid.Parse(node.Id));
                var detail = node.Details;
                ValidateTask(detail.StartDateTime, detail.EndDateTime, detail.WorkEstimateMinutes,
                    detail.AssigneeMemberId, members);
                if (detail.SuspensionPeriods.Any(p => !TaskStateRules.ValidDates(p.StartDateTime, p.EndDateTime)))
                    throw new InvalidDataException("Suspension ends before it starts");
                if (detail.CollaboratorMemberIds.Any(id => !members.Contains(id)))
                    throw new InvalidDataException("Invalid task details");
                foreach (var entry in detail.ProgressHistory ?? [])
                {
                    Register(entry.Id);
                    ValidateEntry(entry);
                }
                foreach (var port in node.Ports)
                    Register(Guid.Parse(port.Id));
            }
            foreach (var line in editor.Connections)
                Register(Guid.Parse(line.Id));
            Dependencies(editor.Nodes, editor.Connections);
        }
    }

    internal static void ValidateEntry(ProgressEntry entry)
    {
        if (entry.Percent is < 0 or > 100 || string.IsNullOrWhiteSpace(entry.Evidence) ||
            entry.VerifiedAt == default || entry.VerifiedAt > DateTimeOffset.UtcNow ||
            (entry.Percent < 100 && string.IsNullOrWhiteSpace(entry.Remaining)))
            throw new InvalidDataException("Invalid progress evidence");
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
