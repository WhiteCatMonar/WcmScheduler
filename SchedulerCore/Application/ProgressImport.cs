using SchedulerCore.Models.SaveData;
using System.Text.Json;

namespace SchedulerCore.Application;

public sealed record ImportTarget(Guid ProjectId, string? ProjectName, Guid TaskId, string? TaskName,
    IReadOnlyList<ProgressEntry> Added, int Replayed,
    IReadOnlyList<WorkEventEntry>? AddedWork = null, int ReplayedWork = 0);

public sealed record ProgressImportPlan(RootSaveDataModel? Candidate, IReadOnlyList<ImportTarget> Targets, string? Rejection);

// Only external suffixes are transferable. Never infer eligibility from the
// presentation diff: even fields without a dedicated preview must match.
public static class ProgressImport
{
    private readonly record struct Target(Guid Project, Guid Task);
    private sealed record TaskData(string? ProjectName, NodeDetailsDataModel Details);
    private sealed record Suffixes(ProgressEntry[] Progress, WorkEventEntry[] Work);

    public static ProgressImportPlan Plan(RootSaveDataModel baseline, RootSaveDataModel local, RootSaveDataModel external)
    {
        try
        {
            WorkspaceValidator.Validate(baseline);
            WorkspaceValidator.Validate(local);
            WorkspaceValidator.Validate(external);
            return Build(baseline, local, external);
        }
        catch (Exception ex) when (ex is InvalidDataException or FormatException or JsonException)
        {
            return Reject("データの検証に失敗しました。 " + ex.Message);
        }
    }

    private static ProgressImportPlan Build(RootSaveDataModel baseline, RootSaveDataModel local, RootSaveDataModel external)
    {
        var original = Index(baseline);
        var stripped = Copy(external);
        var suffixes = new Dictionary<Target, Suffixes>();
        foreach (var (key, task) in Index(stripped))
        {
            if (!original.TryGetValue(key, out var prior))
                return Reject("外部版にタスクの追加または移動があります。");
            if (!PreservesPrefix(task.Details.ProgressHistory, prior.Details.ProgressHistory, Identical) ||
                !PreservesPrefix(task.Details.WorkHistory, prior.Details.WorkHistory, ProjectWorkEvents.Identical))
                return Reject("外部版で既存の記録が削除・変更・並べ替えされています。");
            var progress = Suffix(task.Details.ProgressHistory, prior.Details.ProgressHistory);
            var work = Suffix(task.Details.WorkHistory, prior.Details.WorkHistory);
            if (progress.Length == 0 && work.Length == 0) continue;
            suffixes.Add(key, new(progress, work));
            if (progress.Length != 0) task.Details.ProgressHistory = prior.Details.ProgressHistory;
            if (work.Length != 0) task.Details.WorkHistory = prior.Details.WorkHistory;
        }

        // Removing just the proposed additions must reproduce the entire baseline,
        // including collection order, optional values, port IDs and calendars.
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(baseline), JsonSerializer.SerializeToElement(stripped)))
            return Reject("外部版に進捗・作業記録の末尾追記以外の変更があります。");
        if (suffixes.Count == 0) return Reject("外部版に新たな進捗・作業記録がありません。");

        var candidate = Copy(local);
        var screen = Index(candidate);
        var targets = new List<ImportTarget>();
        foreach (var (key, entries) in suffixes)
        {
            if (!screen.TryGetValue(key, out var task))
                return Reject("画面で対象タスクが削除または別プロジェクトへ移動されています。");
            if (!PreservesPrefix(task.Details.ProgressHistory, original[key].Details.ProgressHistory, Identical) ||
                !PreservesPrefix(task.Details.WorkHistory, original[key].Details.WorkHistory, ProjectWorkEvents.Identical))
                return Reject("画面で対象タスクの基準履歴が変更されています。");

            var progress = Merge(entries.Progress, () => task.Details.ProgressHistory, e => e.Id,
                Identical, entry => ProjectProgress.Record(candidate, key.Project, key.Task, entry));
            if (progress.Rejection != null) return Reject(progress.Rejection);
            var work = Merge(entries.Work, () => task.Details.WorkHistory, e => e.Id,
                ProjectWorkEvents.Identical, entry => ProjectWorkEvents.Record(candidate, key.Project, key.Task, entry));
            if (work.Rejection != null) return Reject(work.Rejection);

            targets.Add(new(key.Project, task.ProjectName, key.Task, task.Details.TaskName,
                progress.Added.AsReadOnly(), entries.Progress.Length - progress.Added.Count,
                work.Added.AsReadOnly(), entries.Work.Length - work.Added.Count));
        }
        WorkspaceValidator.Validate(candidate);
        return new(candidate, targets.AsReadOnly(), null);
    }

    private static (List<T> Added, string? Rejection) Merge<T>(T[] entries, Func<List<T>?> readHistory,
        Func<T, Guid> id, Func<T, T, bool> identical, Action<T> append)
    {
        var known = (readHistory() ?? []).ToDictionary(id);
        var added = new List<T>();
        foreach (var entry in entries)
        {
            if (known.TryGetValue(id(entry), out var retry))
            {
                if (!identical(retry, entry)) return (added, "同じ記録IDに異なる内容があります。");
                continue;
            }
            append(entry);
            added.Add(entry);
        }
        // Replayed records must appear in external suffix order. Preserve the
        // local ordering and never move an existing entry to make a retry fit.
        var next = 0;
        foreach (var recorded in readHistory() ?? [])
            if (next < entries.Length && id(recorded) == id(entries[next])) next++;
        return next == entries.Length ? (added, null) : (added, "双方の記録追記の順序が一致しません。");
    }

    private static bool Identical(ProgressEntry a, ProgressEntry b) =>
        a == b && a.VerifiedAt.EqualsExact(b.VerifiedAt);

    private static bool PreservesPrefix<T>(List<T>? history, List<T>? prefix, Func<T, T, bool> identical) =>
        prefix == null || (history != null && history.Count >= prefix.Count &&
            prefix.Zip(history).All(pair => identical(pair.First, pair.Second)));

    private static T[] Suffix<T>(List<T>? history, List<T>? prefix) =>
        history?.Skip(prefix?.Count ?? 0).ToArray() ?? [];

    private static Dictionary<Target, TaskData> Index(RootSaveDataModel root) =>
        root.Projects.SelectMany(p => p.TaskEditor.Nodes.Select(n =>
            (Key: new Target(p.ProjectId, Guid.Parse(n.Id)), Data: new TaskData(p.ProjectName, n.Details))))
            .ToDictionary(item => item.Key, item => item.Data);

    private static RootSaveDataModel Copy(RootSaveDataModel root) =>
        JsonSerializer.SerializeToElement(root).Deserialize<RootSaveDataModel>()!;

    private static ProgressImportPlan Reject(string reason) => new(null, [], reason);
}
