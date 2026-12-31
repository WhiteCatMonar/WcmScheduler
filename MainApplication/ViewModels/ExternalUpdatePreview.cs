using MainApplication.ViewModels.Core;
using System.Windows.Input;
using SchedulerCore.Application;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace MainApplication.ViewModels;

public enum ExternalDecision { Defer, AcceptExternal, OverwriteDraft, ImportProgress }

public sealed class ExternalUpdatePreview
{
    public ExternalUpdatePreview(IReadOnlyList<WorkspaceChange> changes, bool dirty, string? error = null,
        ProgressImportPlan? import = null)
    {
        CanImport = error == null && import?.Candidate != null;
        ImportSummary = CanImport ? Describe(import!.Targets) :
            "取り込み不可　" + (import?.Rejection ?? "追記だけの変更か確認できません。");
        ImportCommand = new RelayCommand(() =>
        {
            if (CanImport) Decided?.Invoke(ExternalDecision.ImportProgress);
        }, () => CanImport);
        AcceptCommand = new RelayCommand(() =>
        {
            if (CanAcceptExternal) Decided?.Invoke(ExternalDecision.AcceptExternal);
        }, () => CanAcceptExternal);
        OverwriteCommand = new RelayCommand(() => Decided?.Invoke(ExternalDecision.OverwriteDraft));
        DeferCommand = new RelayCommand(() => Decided?.Invoke(ExternalDecision.Defer));
        Rows = changes.OrderBy(c => c.Kind).ThenBy(c => c.Field is not ("progress-history" or "work-history"))
            .Select(c => new PreviewRow(c)).ToArray();
        CanAcceptExternal = error == null;
        int Count(ChangeKind kind) => changes.Count(c => c.Kind == kind);
        Summary = error != null ? "比較不可　" + error : (changes.Count == 0 ? "保存内容に差はありません。" :
            $"競合 {Count(ChangeKind.Conflict)}　独立した追記 {Count(ChangeKind.IndependentAppend)}　" +
            $"画面のみ {Count(ChangeKind.LocalOnly)}　外部のみ {Count(ChangeKind.ExternalOnly)}　" +
            $"双方同一 {Count(ChangeKind.SameChange)}　順序要確認 {Count(ChangeKind.OrderReview)}");
        Impact = (dirty ? "画面に未保存の変更があります。" : "") +
            "部分マージは取り込みの可否を確認してください。外部版の採用で画面の変更とUndo履歴を、画面で上書きすると外部の変更を失います。順序も選択版になります。\n" +
            "両方を残す：保留 → ファイル → 名前を付けて保存（別ファイル名）。保留中は自動保存を停止します。";
    }

    private static string Describe(IReadOnlyList<ImportTarget> targets)
    {
        var lines = targets.Select(t =>
        {
            var sources = t.Added.GroupBy(e => e.Source ?? "不明").Select(g => $"検証 {g.Key} {g.Count()}件")
                .Concat((t.AddedWork ?? []).GroupBy(e => e.Source).Select(g => $"作業 {g.Key} {g.Count()}件"));
            var replayed = t.Replayed + t.ReplayedWork;
            var retry = replayed == 0 ? "" : $"　登録済み {replayed}件";
            return $"{t.ProjectName ?? "無題"} [{t.ProjectId}] / {t.TaskName ?? "無題"} [{t.TaskId}]　" +
                string.Join("、", sources) + retry;
        });
        return $"取り込み {targets.Sum(t => t.Added.Count + (t.AddedWork?.Count ?? 0))}件。編集版のみ更新し、Undo/Redo履歴をリセットします。\n" +
            string.Join("\n", lines);
    }

    public string ImportSummary { get; }
    public bool CanImport { get; }
    public ICommand ImportCommand { get; }
    public event Action<ExternalDecision>? Decided;
    public ICommand AcceptCommand { get; }
    public ICommand OverwriteCommand { get; }
    public ICommand DeferCommand { get; }

    public string Summary { get; }
    public string Impact { get; }
    public bool CanAcceptExternal { get; }
    public IReadOnlyList<PreviewRow> Rows { get; }
}

public sealed class PreviewRow(WorkspaceChange change)
{
    private static readonly JsonSerializerOptions Readable = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = true
    };

    public bool IsConflict => change.Kind == ChangeKind.Conflict;
    public string Target => change.Target;
    public string Identity => change.Id == Guid.Empty ? Target : $"{Target}　{change.Id}";
    public string Classification => change.Kind switch
    {
        ChangeKind.Conflict when change.DeletedMembers != null => "参照先削除",
        ChangeKind.Conflict => "競合",
        ChangeKind.OrderReview => "順序要確認",
        ChangeKind.LocalOnly => "画面のみ",
        ChangeKind.ExternalOnly => "外部のみ",
        ChangeKind.IndependentAppend => change.Local.ValueKind == JsonValueKind.Undefined ? "外部の追記" : "画面の追記",
        _ => "双方同一"
    };
    public string Field => change.Field switch
    {
        "projects" => "プロジェクト",
        "nodes" => "タスク",
        "project-name" => "プロジェクト名",
        "task-name" => "タスク名",
        "progress-history" => "検証進捗",
        "work-history" => "作業の観測記録",
        "predecessors" => "先行タスク",
        "connections" or "from-port-id" or "to-port-id" => "依存接続",
        "assignee-member-id" => "担当",
        "collaborator-member-ids" => "協力者",
        "start-date-time" => "開始予定",
        "end-date-time" => "終了予定",
        "work-estimate-minutes" => "見積（分）",
        "suspension-periods" => "中断期間",
        "position" => "配置",
        "comment" => "コメント",
        "member-info" => "参加メンバー",
        "members.order" => "メンバー順",
        "connections.order" => "接続順",
        "projects.order" => "プロジェクト順",
        "nodes.order" => "タスク順",
        "progress-history.order" => "検証記録順",
        "work-history.order" => "作業記録順",
        _ => "その他・" + change.Field
    };

    public string? Notice => change.DeletedMembers == null ? null :
        "片方で削除したメンバーをもう片方で新たに参照しています。 " + string.Join("、", change.DeletedMembers);
    public string Baseline => Format(change.Baseline);
    public string Local => Format(change.Local);
    public string External => Format(change.External);

    private string Format(JsonElement data)
    {
        if (change.Field.EndsWith(".order", StringComparison.Ordinal))
        {
            var ids = data.EnumerateArray().Select((id, i) => $"{i + 1}. {id}");
            return data.GetArrayLength() == 0 ? "（なし）" : string.Join(Environment.NewLine, ids);
        }
        if (data.ValueKind == JsonValueKind.Undefined) return "（なし）";
        if (data.ValueKind == JsonValueKind.Null) return "（未設定）";
        if (data.ValueKind == JsonValueKind.String) return data.GetString() is "" ? "（空欄）" : data.ToString();
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("type", out var type) &&
            type.ToString() == "progress-history" && data.TryGetProperty("value", out var entry))
        {
            var source = entry.TryGetProperty("source", out var route) ? route.ToString() : "不明";
            return $"{entry.GetProperty("percent")}%　{source}　{entry.GetProperty("evidence")}\n" +
                $"残件　{entry.GetProperty("remaining")}\n検証　{entry.GetProperty("verified-at")}\n" +
                $"対象ID　{data.GetProperty("parent")}";
        }
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("type", out var workType) &&
            workType.ToString() == "work-history" && data.TryGetProperty("value", out var work))
        {
            var reference = work.TryGetProperty("reference", out var link) ? link.ToString() : "";
            return $"{work.GetProperty("state")}　{work.GetProperty("actor")}　{work.GetProperty("source")}（観測）\n" +
                $"根拠　{work.GetProperty("evidence")}\n残件　{work.GetProperty("remaining")}\n日時　{work.GetProperty("occurred-at")}\n" +
                $"参照　{reference}\n対象ID　{data.GetProperty("parent")}";
        }
        return JsonSerializer.Serialize(data, Readable);
    }
}
