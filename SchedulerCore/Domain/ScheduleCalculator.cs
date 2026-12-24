namespace SchedulerCore.Domain;

public sealed record ScheduleInput(Guid Id, DateTime? Start, DateTime? End, int EstimateMinutes,
    bool Ready, IReadOnlyList<Guid> Predecessors, IReadOnlyList<SuspensionPeriodRange> Pauses,
    Func<DateOnly, int> WorkMinutes);

public sealed record ScheduleResult(DateTime Start, DateTime End, string? Error = null);

public static class ScheduleCalculator
{
    public static IReadOnlyDictionary<Guid, ScheduleResult> Calculate(IEnumerable<ScheduleInput> tasks, DateTime now)
    {
        var inputs = tasks.ToDictionary(t => t.Id);
        var results = new Dictionary<Guid, ScheduleResult>();
        foreach (var id in DependencyGraph.Order(inputs.Keys, key => inputs[key].Predecessors))
            results.Add(id, CalculateOne(inputs[id], results, now));
        return results;
    }

    private static ScheduleResult CalculateOne(ScheduleInput task,
        Dictionary<Guid, ScheduleResult> previous, DateTime now)
    {
        var start = task.Start;
        var end = task.End;
        ScheduleResult Fail(string error) => new(start ?? end ?? now.Date, start ?? end ?? now.Date, error);
        if (start != null && end != null)
            return new(start.Value, end <= start ? start.Value.AddMinutes(1) : end.Value);
        if (task.EstimateMinutes <= 0)
            return Fail("見積時間が未設定です");

        if (start == null && end == null)
        {
            foreach (var key in task.Predecessors)
            {
                var prior = previous[key];
                if (prior.Error != null) return Fail("前段タスクの予定を算定できません");
                if (start == null || prior.End > start) start = prior.End;
            }
            start ??= now.Date;
            if (task.Ready && start < now) start = now;
        }

        var calculated = ShiftWorkTime(start ?? end!.Value, task.EstimateMinutes, start == null,
            task.WorkMinutes, NormalizePauses(task.Pauses));
        if (calculated == null) return Fail("計算範囲内に必要な稼働時間がありません");
        return new(start ?? calculated.Value, end ?? calculated.Value);
    }

    public static IReadOnlyList<SuspensionPeriodRange> NormalizePauses(IEnumerable<SuspensionPeriodRange> pauses)
    {
        var result = new List<SuspensionPeriodRange>();
        foreach (var pause in pauses.OrderBy(p => p.StartDateTime))
        {
            if (pause.EndDateTime < pause.StartDateTime)
                throw new ArgumentException("Suspension ends before it starts", nameof(pauses));
            if (pause.EndDateTime == pause.StartDateTime) continue;
            if (result.Count == 0 || result[^1].EndDateTime < pause.StartDateTime)
                result.Add(pause);
            else if (result[^1].EndDateTime < pause.EndDateTime)
                result[^1] = new(result[^1].StartDateTime, pause.EndDateTime);
        }
        return result;
    }

    // 日ごとの稼働区間から中断を除き、順算と逆算で同じ区間を使用する。
    private static DateTime? ShiftWorkTime(DateTime anchor, int minutes, bool backwards,
        Func<DateOnly, int> workMinutes, IReadOnlyList<SuspensionPeriodRange> pauses)
    {
        var remaining = TimeSpan.FromMinutes(minutes);
        var day = anchor.Date;
        // 全日休業や参加期間終了後も探索を有限にする。
        for (var count = 0; count < 36525 && day < DateTime.MaxValue.Date; count++)
        {
            var left = backwards ? day : Max(day, anchor);
            var right = day.AddMinutes(Math.Clamp(workMinutes(DateOnly.FromDateTime(day)), 0, 1440));
            if (backwards)
                right = Min(right, anchor);

            for (int i = 0; left < right && i < pauses.Count; i++)
            {
                var pause = pauses[backwards ? pauses.Count - 1 - i : i];
                if (pause.EndDateTime <= left || pause.StartDateTime >= right)
                    continue;
                var available = backwards ? right - Min(right, pause.EndDateTime)
                                          : Max(left, pause.StartDateTime) - left;
                if (remaining <= available)
                    return backwards ? right - remaining : left + remaining;
                remaining -= available;
                if (backwards)
                    right = pause.StartDateTime;
                else
                    left = pause.EndDateTime;
            }

            if (left < right)
            {
                if (remaining <= right - left)
                    return backwards ? right - remaining : left + remaining;
                remaining -= right - left;
            }
            if (backwards && day == DateTime.MinValue)
                break;
            day = day.AddDays(backwards ? -1 : 1);
        }
        return null;
    }


    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
}
