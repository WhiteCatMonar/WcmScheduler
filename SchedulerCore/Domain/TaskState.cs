namespace SchedulerCore.Domain;

public enum TaskState { Ready, Pending, InProgress, Done }

public static class TaskStateRules
{
    public static bool ValidDates(DateTime? start, DateTime? end) => !(start > end);

    public static TaskState Evaluate(DateTime? start, DateTime? end, DateTime now,
        IEnumerable<(DateTime? Start, DateTime? End)> pauses, IEnumerable<DateTime?> predecessorEnds)
    {
        if (end <= now) return TaskState.Done;
        if (pauses.Any(p => p.Start <= now && now <= p.End) || predecessorEnds.Any(previous => !(previous <= now)))
            return TaskState.Pending;
        return start <= now ? TaskState.InProgress : TaskState.Ready;
    }
}

public readonly record struct TaskCounts(int Ready, int Pending, int InProgress, int Done)
{
    public int Total => Ready + Pending + InProgress + Done;
    public int Percent => Total == 0 ? 0 : (int)Math.Round(100.0 * Done / Total);

    public static TaskCounts Count(IEnumerable<TaskState> states)
    {
        int ready = 0, pending = 0, active = 0, done = 0;
        foreach (var state in states)
        {
            switch (state)
            {
                case TaskState.Ready: ready++; break;
                case TaskState.Pending: pending++; break;
                case TaskState.InProgress: active++; break;
                case TaskState.Done: done++; break;
                default: throw new ArgumentOutOfRangeException(nameof(states));
            }
        }
        return new(ready, pending, active, done);
    }
}
