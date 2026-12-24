namespace SchedulerCore.Domain;

public enum TaskState { Ready, Pending, InProgress, Done }

public static class TaskStateRules
{
    public static TaskState Evaluate(DateTime? start, DateTime? end, DateTime now, Func<bool> blocked)
    {
        if (end <= now) return TaskState.Done;
        if (blocked()) return TaskState.Pending;
        return start <= now ? TaskState.InProgress : TaskState.Ready;
    }
}
