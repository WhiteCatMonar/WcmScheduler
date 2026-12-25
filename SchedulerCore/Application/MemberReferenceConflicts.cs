using SchedulerCore.Models.SaveData;

namespace SchedulerCore.Application;

internal static class MemberReferenceConflicts
{
    private readonly record struct Reference(Guid Owner, string Field, Guid Member);

    // Only new relationships conflict with a deletion. An unchanged relationship
    // may have been removed together with the member on the other side.
    public static void Mark(List<WorkspaceChange> rows, RootSaveDataModel baseline,
        RootSaveDataModel local, RootSaveDataModel external)
    {
        var members = baseline.Members.Select(m => m.MemberId).ToHashSet();
        var deletedLocally = members.Except(local.Members.Select(m => m.MemberId)).ToHashSet();
        var deletedExternally = members.Except(external.Members.Select(m => m.MemberId)).ToHashSet();
        if (deletedLocally.Count == 0 && deletedExternally.Count == 0) return;

        var conflicts = References(local).Where(r => deletedExternally.Contains(r.Member))
            .Concat(References(external).Where(r => deletedLocally.Contains(r.Member)))
            .Except(References(baseline)).ToLookup(r => r.Owner);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            // Added projects and tasks are represented by a whole-object row.
            var ids = conflicts[row.Id].Where(r => row.Field == r.Field || row.Field is "projects" or "nodes")
                .Select(r => r.Member).Distinct().ToArray();
            if (ids.Length > 0)
                rows[i] = row with { Kind = ChangeKind.Conflict, DeletedMembers = ids };
        }
    }

    private static IEnumerable<Reference> References(RootSaveDataModel root)
    {
        foreach (var project in root.Projects)
        {
            foreach (var participation in project.MemberInfo)
                yield return new(project.ProjectId, "member-info", participation.MemberId);
            foreach (var node in project.TaskEditor.Nodes)
            {
                var id = Guid.Parse(node.Id);
                if (node.Details.AssigneeMemberId is Guid assignee)
                    yield return new(id, "assignee-member-id", assignee);
                foreach (var member in node.Details.CollaboratorMemberIds)
                    yield return new(id, "collaborator-member-ids", member);
            }
        }
    }
}
