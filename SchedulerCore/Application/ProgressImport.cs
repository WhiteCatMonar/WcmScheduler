using SchedulerCore.Models.SaveData;
using System.Text.Json;

namespace SchedulerCore.Application;

public sealed record ImportTarget(Guid ProjectId, string? ProjectName, Guid TaskId, string? TaskName,
    IReadOnlyList<ProgressEntry> Added, int Replayed);

public sealed record ProgressImportPlan(RootSaveDataModel? Candidate, IReadOnlyList<ImportTarget> Targets, string? Rejection);

// Only external suffixes are transferable. Never infer eligibility from the
// presentation diff: even fields without a dedicated preview must match.
public static class ProgressImport
{
    private readonly record struct Target(Guid Project, Guid Task);
    private sealed record TaskData(string? ProjectName, NodeDetailsDataModel Details);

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
        var suffixes = new Dictionary<Target, ProgressEntry[]>();
        foreach (var (key, task) in Index(stripped))
        {
            if (!original.TryGetValue(key, out var prior))
                return Reject("外部版にタスクの追加または移動があります。");
            var history = task.Details.ProgressHistory;
            var prefix = prior.Details.ProgressHistory;
            if (!PreservesPrefix(history, prefix))
                return Reject("外部版で既存の記録が削除・変更・並べ替えされています。");
            int count = prefix?.Count ?? 0;
            if (history == null || history.Count == count) continue;
            suffixes.Add(key, history.Skip(count).ToArray());
            task.Details.ProgressHistory = prefix;
        }

        // Removing just the proposed additions must reproduce the entire baseline,
        // including collection order, optional values, port IDs and calendars.
        if (!JsonElement.DeepEquals(JsonSerializer.SerializeToElement(baseline), JsonSerializer.SerializeToElement(stripped)))
            return Reject("外部版に進捗の末尾追記以外の変更があります。");
        if (suffixes.Count == 0) return Reject("外部版に新たな進捗記録がありません。");

        var candidate = Copy(local);
        var screen = Index(candidate);
        var targets = new List<ImportTarget>();
        foreach (var (key, entries) in suffixes)
        {
            if (!screen.TryGetValue(key, out var task))
                return Reject("画面で対象タスクが削除または別プロジェクトへ移動されています。");
            var history = task.Details.ProgressHistory;
            if (!PreservesPrefix(history, original[key].Details.ProgressHistory))
                return Reject("画面で対象タスクの基準履歴が変更されています。");

            var known = history?.ToDictionary(e => e.Id) ?? [];
            var added = new List<ProgressEntry>();
            foreach (var entry in entries)
            {
                if (known.TryGetValue(entry.Id, out var retry))
                {
                    if (!Identical(retry, entry)) return Reject("同じ記録IDに異なる内容があります。");
                    continue;
                }
                ProjectProgress.Record(candidate, key.Project, key.Task, entry);
                added.Add(entry);
            }
            // Replay may skip an entry that is already on screen. Preserve the
            // external suffix order as well as the untouched local history.
            var next = 0;
            foreach (var recorded in task.Details.ProgressHistory!)
                if (next < entries.Length && recorded.Id == entries[next].Id)
                    next++;
            if (next != entries.Length)
                return Reject("双方の進捗追記の順序が一致しません。");

            targets.Add(new(key.Project, task.ProjectName, key.Task, task.Details.TaskName,
                added.AsReadOnly(), entries.Length - added.Count));
        }
        WorkspaceValidator.Validate(candidate);
        return new(candidate, targets.AsReadOnly(), null);
    }

    private static bool Identical(ProgressEntry a, ProgressEntry b) =>
        a == b && a.VerifiedAt.EqualsExact(b.VerifiedAt);

    private static bool PreservesPrefix(List<ProgressEntry>? history, List<ProgressEntry>? prefix) =>
        prefix == null || (history != null && history.Count >= prefix.Count &&
            prefix.Zip(history).All(pair => Identical(pair.First, pair.Second)));

    private static Dictionary<Target, TaskData> Index(RootSaveDataModel root) =>
        root.Projects.SelectMany(p => p.TaskEditor.Nodes.Select(n =>
            (Key: new Target(p.ProjectId, Guid.Parse(n.Id)), Data: new TaskData(p.ProjectName, n.Details))))
            .ToDictionary(item => item.Key, item => item.Data);

    private static RootSaveDataModel Copy(RootSaveDataModel root) =>
        JsonSerializer.SerializeToElement(root).Deserialize<RootSaveDataModel>()!;

    private static ProgressImportPlan Reject(string reason) => new(null, [], reason);
}
