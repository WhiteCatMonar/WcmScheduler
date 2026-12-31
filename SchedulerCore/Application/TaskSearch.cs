using SchedulerCore.Domain;
using SchedulerCore.Models.SaveData;

namespace SchedulerCore.Application;

public enum VerificationFilter { Unrecorded, Partial, Verified }

public sealed record TaskQuery(Guid? ProjectId = null, string? Query = null,
    VerificationFilter? Verification = null, TaskState? Status = null);

public sealed record TaskMatch(Guid ProjectId, string? ProjectName, TaskSummary Item);

// Resolve schedule state and latest evidence once per snapshot. Preserve saved
// project and task order, including tasks with identical display names.
public sealed class TaskSearch
{
    private readonly HashSet<Guid> projectIds;
    private readonly TaskMatch[] tasks;

    public TaskSearch(RootSaveDataModel root, DateTime asOf)
    {
        projectIds = root.Projects.Select(p => p.ProjectId).ToHashSet();
        tasks = root.Projects.SelectMany(p => ProjectProgress.Describe(p, asOf).Tasks
            .Select(item => new TaskMatch(p.ProjectId, p.ProjectName, item))).ToArray();
    }

    public IReadOnlyList<TaskMatch> Find(TaskQuery query)
    {
        if (query.ProjectId is Guid id && (id == Guid.Empty || !projectIds.Contains(id)))
            throw new ArgumentException("Unknown projectId");
        if (query.Status is { } state && !Enum.IsDefined(state))
            throw new ArgumentException("Unknown status");
        if (query.Verification is { } filter && !Enum.IsDefined(filter))
            throw new ArgumentException("Unknown verification");

        var term = query.Query?.Trim();
        var status = query.Status?.ToString();
        bool Contains(string? text) => text?.Contains(term!, StringComparison.OrdinalIgnoreCase) == true;

        return tasks.Where(row =>
        {
            if (query.ProjectId.HasValue && row.ProjectId != query.ProjectId) return false;
            var task = row.Item;
            if (status != null && task.Status != status) return false;
            var verification = task.Progress?.Percent switch
            {
                null => VerificationFilter.Unrecorded,
                100 => VerificationFilter.Verified,
                _ => VerificationFilter.Partial
            };
            if (query.Verification.HasValue && query.Verification != verification) return false;
            return string.IsNullOrEmpty(term) || Contains(row.ProjectName) || Contains(task.Name) ||
                Contains(task.Progress?.Evidence) || Contains(task.Progress?.Remaining) ||
                Contains(task.WorkEvent?.Actor) || Contains(task.WorkEvent?.State) || Contains(task.WorkEvent?.Evidence) ||
                Contains(task.WorkEvent?.Remaining) || Contains(task.WorkEvent?.Reference) ||
                Contains(task.TaskId) || Contains(row.ProjectId.ToString());
        }).ToArray();
    }
}
