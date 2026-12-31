namespace SchedulerCore.Domain;

[Flags]
public enum ProgressErrors
{
    None = 0,
    Percent = 1,
    Evidence = 2,
    Remaining = 4,
    VerifiedAt = 8
}

public static class ProgressRules
{
    public static ProgressErrors Check(int? percent, string? evidence, string? remaining,
        DateTimeOffset? verifiedAt, DateTimeOffset now)
    {
        var errors = ProgressErrors.None;
        if (percent is null or < 0 or > 100) errors |= ProgressErrors.Percent;
        if (string.IsNullOrWhiteSpace(evidence)) errors |= ProgressErrors.Evidence;
        if (percent != 100 && string.IsNullOrWhiteSpace(remaining)) errors |= ProgressErrors.Remaining;
        if (verifiedAt == null || verifiedAt == default(DateTimeOffset) || verifiedAt > now)
            errors |= ProgressErrors.VerifiedAt;
        return errors;
    }
}
