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
            var ports = new Dictionary<string, (NodeDataModel node, string type)>();
            var predecessors = editor.Nodes.ToDictionary(n => n, _ => new List<NodeDataModel>());
            foreach (var node in editor.Nodes)
            {
                Register(Guid.Parse(node.Id));
                var detail = node.Details;
                if (detail.StartDateTime > detail.EndDateTime || detail.WorkEstimateMinutes < 0 ||
                    (detail.AssigneeMemberId is Guid assignee && !members.Contains(assignee)) ||
                    detail.CollaboratorMemberIds.Any(id => !members.Contains(id)))
                    throw new InvalidDataException("Invalid task details");
                foreach (var entry in detail.ProgressHistory ?? [])
                {
                    Register(entry.Id);
                    if (entry.Percent is < 0 or > 100 || string.IsNullOrWhiteSpace(entry.Evidence) ||
                        entry.VerifiedAt == default || entry.VerifiedAt > DateTimeOffset.UtcNow ||
                        (entry.Percent < 100 && string.IsNullOrWhiteSpace(entry.Remaining)))
                        throw new InvalidDataException("Invalid progress evidence");
                }
                foreach (var port in node.Ports)
                {
                    Register(Guid.Parse(port.Id));
                    if (port.Type is not ("Input" or "Output"))
                        throw new InvalidDataException("Invalid port type");
                    ports.Add(port.Id, (node, port.Type));
                }
            }
            foreach (var line in editor.Connections)
            {
                Register(Guid.Parse(line.Id));
                if (!ports.TryGetValue(line.FromPortId, out var from) || from.type != "Output" ||
                    !ports.TryGetValue(line.ToPortId, out var to) || to.type != "Input")
                    throw new InvalidDataException("Invalid dependency");
                predecessors[to.node].Add(from.node);
            }
            DependencyGraph.Order(editor.Nodes, node => predecessors[node]);
        }
    }
}
