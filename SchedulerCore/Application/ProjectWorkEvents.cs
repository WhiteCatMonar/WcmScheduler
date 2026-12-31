using SchedulerCore.Models.SaveData;

namespace SchedulerCore.Application;

/// <summary>Append observed work without modifying verified progress or planned dates.</summary>
public static class ProjectWorkEvents
{
    public static WorkEventEntry? Latest(NodeDetailsDataModel details) =>
        details.WorkHistory?.MaxBy(entry => entry.OccurredAt);

    internal static bool Identical(WorkEventEntry a, WorkEventEntry b) =>
        a == b && a.OccurredAt.EqualsExact(b.OccurredAt);

    public static IReadOnlyList<WorkEventEntry> Record(RootSaveDataModel root, Guid projectId,
        Guid taskId, WorkEventEntry entry)
    {
        var task = ProjectChanges.Task(ProjectChanges.Editor(root, projectId), taskId).Details;
        WorkspaceValidator.ValidateWorkEvent(entry);
        if (task.WorkHistory?.SingleOrDefault(e => e.Id == entry.Id) is { } existing)
        {
            if (!Identical(existing, entry)) throw new InvalidOperationException("Work event ID already used");
            return task.WorkHistory.ToArray();
        }
        WorkspaceValidator.ValidateIdentities(root, entry.Id);
        (task.WorkHistory ??= []).Add(entry);
        return task.WorkHistory.ToArray();
    }
}
