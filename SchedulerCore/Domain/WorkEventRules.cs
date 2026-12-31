namespace SchedulerCore.Domain;

public enum WorkEventState { Started, Updated, Waiting, Resumed, Completed, Failed }

public static class WorkEventRules
{
    public static bool Valid(string? actor, string? state, DateTimeOffset occurredAt,
        string? evidence, string? remaining, string? reference, DateTimeOffset now) =>
        !string.IsNullOrWhiteSpace(actor) &&
        state != null && Enum.GetNames<WorkEventState>().Contains(state) &&
        occurredAt != default && occurredAt <= now &&
        !string.IsNullOrWhiteSpace(evidence) &&
        remaining != null && (state == nameof(WorkEventState.Completed) || !string.IsNullOrWhiteSpace(remaining)) &&
        (reference == null || !string.IsNullOrWhiteSpace(reference));
}
